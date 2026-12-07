using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

/// <summary>
/// Взаимодействие игроков друг с другом (механика и отыгрыш).
///
/// На каждом игроке на каждой машине локально создаётся Interactable "человек" (не сетевой компонент:
/// у каждой машины свой, с одинаковым набором действий, поэтому по сети он находится по Id игрока и номеру 0).
///
/// Действия (что видно, решает PersonVisible/PersonLock для конкретного смотрящего, у клиента и у хоста):
///  - ПОДНЯТЬ (удержание, лежит)             → владелец лежащего: ReceiveRevive
///  - ПЕРЕВЯЗАТЬ (удержание, ранен)          → владелец раненого: ReceiveBandage
///  - РАЗВЯЗАТЬ (удержание, связан)          → хост снимает IsRestrained
///  - ВЕСТИ / ОТПУСТИТЬ (связан)             → хост пишет EscortedBy, движение связанного идёт за конвоиром
///  - СВЯЗАТЬ (удержание, сзади или руки вверх, тег RestrainTag) → хост ставит IsRestrained
///  - ОСМОТРЕТЬ (только у смотрящего)        → состояние по синхронизированным данным
///  - СПРОСИТЬ ИМЯ (незнакомец)              → цели приходит просьба представиться
///  - ПРЕДСТАВИТЬСЯ                          → цель запоминает ваше имя
///  - ПОДСАДИТЬСЯ (цель присела)             → вас подбрасывает вверх, как от "замка" из рук
///  - ОТТОЛКНУТЬ                             → толчок цели в сторону от толкающего
///
/// Результат каждого действия возвращается нажавшему (ConfirmPersonAction): уведомление и строка
/// в карточке цели. Цель получает событие (ReceivePersonEvent) со своей стороны.
///
/// Имена: у каждого [Sync] CharacterName (по умолчанию имя Steam, меняется командой /name в чате).
/// Пока не представились, другой игрок видит вас как "НЕЗНАКОМЕЦ" (карточка, чат), если включено
/// HideNamesUntilIntroduced. Знакомства хранятся у каждого игрока свои, до выхода с сервера.
/// </summary>
public sealed partial class FpsPlayer
{
	// ================= Настройки =================
	/// <summary>Чужие имена скрыты, пока игрок не представится (в карточке и в IC-чате).</summary>
	[Property, Group( "Roleplay" )] public bool HideNamesUntilIntroduced { get; set; } = true;

	[Property, Group( "Roleplay" )] public bool AllowPush { get; set; } = true;
	[Property, Group( "Roleplay" ), Range( 50f, 600f )] public float PushForce { get; set; } = 240f;
	[Property, Group( "Roleplay" ), Range( 0f, 10f )] public float PushCooldown { get; set; } = 1.5f;
	[Property, Group( "Roleplay" ), Range( 48f, 160f )] public float PersonInteractDistance { get; set; } = 90f;

	/// <summary>Перевязка: лечит раненого, но не выше BandageMaxFraction от максимума (дальше нужен медик).</summary>
	[Property, Group( "Roleplay" )] public bool AllowBandage { get; set; } = true;
	[Property, Group( "Roleplay" ), Range( 0.5f, 10f )] public float BandageHoldTime { get; set; } = 3f;
	[Property, Group( "Roleplay" ), Range( 1f, 100f )] public float BandageAmount { get; set; } = 20f;
	[Property, Group( "Roleplay" ), Range( 0.1f, 1f )] public float BandageMaxFraction { get; set; } = 0.8f;
	[Property, Group( "Roleplay" ), Range( 0f, 60f )] public float BandageCooldown { get; set; } = 8f;

	/// <summary>Подсадка: на присевшего игрока можно опереться и подпрыгнуть выше.</summary>
	[Property, Group( "Roleplay" )] public bool AllowBoost { get; set; } = true;
	[Property, Group( "Roleplay" ), Range( 100f, 700f )] public float BoostForce { get; set; } = 360f;

	public const int MaxNameLength = 32;
	public const string StrangerName = "НЕЗНАКОМЕЦ";

	// Номера действий в карточке (одинаковые на всех машинах, по ним действие ищется по сети)
	public const string ActRevive = "person.revive";
	public const string ActBandage = "person.bandage";
	public const string ActUntie = "person.untie";
	public const string ActEscort = "person.escort";
	public const string ActRelease = "person.release";
	public const string ActRestrain = "person.restrain";
	public const string ActExamine = "person.examine";
	public const string ActAskName = "person.askname";
	public const string ActIntroduce = "person.introduce";
	public const string ActBoost = "person.boost";
	public const string ActPush = "person.push";

	// ================= Состояние =================
	/// <summary>Имя персонажа (отыгрыш). Задаёт владелец.</summary>
	[Sync] public string CharacterName { get; set; }

	/// <summary>Кого этот игрок знает по имени (ключи PersonKey). Только у владельца.</summary>
	readonly HashSet<Guid> knownPeople = new();

	/// <summary>Кому этот игрок уже представился. Только у владельца.</summary>
	readonly HashSet<Guid> introducedTo = new();

	/// <summary>Кто спрашивал у этого игрока имя (и ещё не получил ответа). Только у владельца.</summary>
	readonly HashSet<Guid> askedMyName = new();

	Interactable personInteract;
	InteractAction actRevive, actBandage, actUntie, actEscort, actRelease, actRestrain,
		actExamine, actAskName, actIntroduce, actBoost, actPush;
	LifeState lastSeenLife = LifeState.Alive;

	// Короткий результат последнего действия над этим игроком (видит только тот, кто нажал)
	string cardFeedback;
	int cardFeedbackTone;
	TimeSince sinceCardFeedback = 999f;
	const float CardFeedbackTime = 5f;

	/// <summary>Постоянный ключ человека: id подключения (не меняется при возрождении), офлайн id объекта.</summary>
	public Guid PersonKey
	{
		get
		{
			var owner = GameObject.Network.OwnerId;
			return owner != Guid.Empty ? owner : GameObject.Id;
		}
	}

	// =====================================================================
	//  Имена
	// =====================================================================
	void InitCharacterName()
	{
		if ( string.IsNullOrWhiteSpace( CharacterName ) )
			CharacterName = SanitizeName( Connection.Local?.DisplayName ) ?? "Оперативник";
	}

	static string SanitizeName( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return null;
		name = string.Join( " ", name.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries ) );
		if ( name.Length > MaxNameLength ) name = name.Substring( 0, MaxNameLength );
		return name.Length > 0 ? name : null;
	}

	/// <summary>Сменить имя своего персонажа. Возвращает false, если имя пустое.</summary>
	public bool SetCharacterName( string name )
	{
		if ( IsProxy ) return false;
		var clean = SanitizeName( name );
		if ( clean is null ) return false;

		CharacterName = clean;
		Notify( "ИМЯ", "ВАС ЗОВУТ: " + clean.ToUpperInvariant(), NoticeKind.Good, 3f );
		return true;
	}

	/// <summary>Знает ли этот игрок другого по имени.</summary>
	public bool Knows( FpsPlayer other )
	{
		if ( other is null ) return false;
		if ( other == this || !HideNamesUntilIntroduced ) return true;
		return knownPeople.Contains( other.PersonKey );
	}

	/// <summary>Имя этого игрока так, как его видит viewer ("НЕЗНАКОМЕЦ", если не знакомы).</summary>
	public string NameFor( FpsPlayer viewer )
	{
		string name = string.IsNullOrWhiteSpace( CharacterName ) ? "БЕЗ ИМЕНИ" : CharacterName;
		if ( viewer is null || viewer.Knows( this ) ) return name;
		return StrangerName;
	}

	string UpperNameFor( FpsPlayer viewer ) => NameFor( viewer ).ToUpperInvariant();

	/// <summary>Свой игрок на этой машине.</summary>
	public static FpsPlayer FindLocal( Scene scene )
	{
		return scene?.GetAllComponents<FpsPlayer>().FirstOrDefault( p => !p.IsProxy && p.localReady );
	}

	public static FpsPlayer FindPlayer( Scene scene, Guid playerObjectId )
	{
		if ( playerObjectId == Guid.Empty ) return null;
		return scene?.Directory.FindByGuid( playerObjectId )?.Components.Get<FpsPlayer>();
	}

	// =====================================================================
	//  Карточка "человек"
	// =====================================================================
	void CreatePersonInteract()
	{
		actRevive = new InteractAction { ActionId = ActRevive, Title = "ПОДНЯТЬ", Subtitle = "ОКАЗАТЬ ПОМОЩЬ", Icon = "medical_services", HoldToInteract = true, HoldDuration = ReviveHoldTime };
		actBandage = new InteractAction { ActionId = ActBandage, Title = "ПЕРЕВЯЗАТЬ", Subtitle = "ОСТАНОВИТЬ КРОВЬ", Icon = "healing", HoldToInteract = true, HoldDuration = BandageHoldTime, Cooldown = BandageCooldown };
		actUntie = new InteractAction { ActionId = ActUntie, Title = "РАЗВЯЗАТЬ", Subtitle = "СНЯТЬ СТЯЖКИ", Icon = "link_off", HoldToInteract = true, HoldDuration = UntieHoldTime };
		actEscort = new InteractAction { ActionId = ActEscort, Title = "ВЕСТИ", Subtitle = "ВЗЯТЬ ПОД КОНВОЙ", Icon = "directions_walk", Cooldown = 0.5f };
		actRelease = new InteractAction { ActionId = ActRelease, Title = "ОТПУСТИТЬ", Subtitle = "ПЕРЕСТАТЬ ВЕСТИ", Icon = "front_hand", Cooldown = 0.5f };
		actRestrain = new InteractAction { ActionId = ActRestrain, Title = "СВЯЗАТЬ", Subtitle = "СТЯЖКИ НА РУКИ", Icon = "link", HoldToInteract = true, HoldDuration = RestrainHoldTime, RequirementSubtitle = "НУЖНЫ СТЯЖКИ / ДОСТУП" };
		actExamine = new InteractAction { Type = InteractionType.Inspect, ActionId = ActExamine, Title = "ОСМОТРЕТЬ", Subtitle = "СОСТОЯНИЕ", Icon = "visibility", LocalOnly = true, Cooldown = 1f };
		actAskName = new InteractAction { ActionId = ActAskName, Title = "СПРОСИТЬ ИМЯ", Subtitle = "КАК ВАС ЗОВУТ?", Icon = "contact_support", Cooldown = 4f };
		actIntroduce = new InteractAction { ActionId = ActIntroduce, Title = "ПРЕДСТАВИТЬСЯ", Subtitle = "НАЗВАТЬ СВОЁ ИМЯ", Icon = "badge", Cooldown = 3f };
		actBoost = new InteractAction { ActionId = ActBoost, Title = "ПОДСАДИТЬСЯ", Subtitle = "ОПЕРЕТЬСЯ И ЗАБРАТЬСЯ ВЫШЕ", Icon = "north", Cooldown = 1.5f };
		actPush = new InteractAction { ActionId = ActPush, Title = "ОТТОЛКНУТЬ", Subtitle = "С ДОРОГИ", Icon = "back_hand", Cooldown = PushCooldown };

		// Старые копии (например, пришедшие в снимке объекта от хоста старой версии) убираем:
		// у каждой машины должна быть ровно одна своя карточка, иначе номер компонента не совпадёт.
		foreach ( var old in Components.GetAll<Interactable>( FindMode.EverythingInSelf ).ToList() )
			old.Destroy();

		personInteract = Components.Create<Interactable>();
		personInteract.Flags |= ComponentFlags.NotNetworked;
		personInteract.ObjectName = StrangerName;
		personInteract.UseHighlight = false;
		personInteract.MaxDistance = PersonInteractDistance;
		personInteract.RequireLineOfSight = true;
		personInteract.AllowConeAssist = true;
		personInteract.Priority = 10;
		personInteract.Actions = new List<InteractAction>
		{
			actRevive, actBandage, actUntie, actEscort, actRelease, actRestrain,
			actExamine, actAskName, actIntroduce, actBoost, actPush
		};

		personInteract.CanInteractCondition = ( who, act ) => PersonVisible( who?.Components.Get<FpsPlayer>(), act );
		personInteract.LockCondition = ( who, act ) => PersonLock( who?.Components.Get<FpsPlayer>(), act );
		personInteract.InteractedHost += OnPersonInteractHost;
		personInteract.Interacted += OnPersonInteract;

		UpdatePersonInteract();
	}

	/// <summary>Видно ли действие игроку viewer. Только по синхронизированным данным (хост проверяет так же).</summary>
	bool PersonVisible( FpsPlayer viewer, InteractAction act )
	{
		if ( viewer is null || viewer == this ) return false;

		bool alive = Life == LifeState.Alive;
		bool down = Life == LifeState.Down;
		// Знакомства есть только у владельца смотрящего: у хоста про чужие знакомства не знаем и не скрываем
		bool viewerIsLocal = !viewer.IsProxy;

		switch ( act.ActionId )
		{
			case ActRevive: return AllowRevive && down;
			case ActBandage: return AllowBandage && alive && Health < MaxHealth - 0.5f;
			case ActUntie: return IsRestrained && (alive || down);
			case ActEscort: return AllowEscort && IsRestrained && alive && EscortedBy == Guid.Empty;
			case ActRelease: return IsRestrained && EscortedBy == viewer.GameObject.Id;
			case ActRestrain: return AllowRestrain && alive && !IsRestrained;
			case ActExamine: return true;
			case ActAskName: return alive && !(viewerIsLocal && viewer.Knows( this ));
			case ActIntroduce: return alive;
			case ActBoost: return AllowBoost && alive && !IsRestrained && Stance == PlayerStance.Crouch && viewer.Stance == PlayerStance.Stand;
			case ActPush: return AllowPush && alive && Stance != PlayerStance.Prone && !IsClimbing;
		}

		return true;
	}

	/// <summary>Причина, по которой видимое действие сейчас нельзя выполнить (null = можно).</summary>
	string PersonLock( FpsPlayer viewer, InteractAction act )
	{
		if ( viewer is null ) return null;

		switch ( act.ActionId )
		{
			case ActBandage:
				if ( Health >= MaxHealth * BandageMaxFraction - 0.5f )
					return "НУЖЕН МЕДИК: ПЕРЕВЯЗКА НЕ ПОМОЖЕТ";
				break;

			case ActRestrain:
				if ( !HandsUp && !IsBehind( viewer ) )
					return "ТОЛЬКО СЗАДИ ИЛИ С ПОДНЯТЫМИ РУКАМИ";
				break;

			case ActEscort:
				if ( viewer.IsEscorting )
					return "ВЫ УЖЕ ВЕДЁТЕ ДРУГОГО";
				break;
		}

		return null;
	}

	/// <summary>Стоит ли viewer за спиной у этого игрока (по взгляду этого игрока).</summary>
	bool IsBehind( FpsPlayer viewer )
	{
		var toViewer = (viewer.WorldPosition - WorldPosition).WithZ( 0f );
		if ( toViewer.Length < 0.01f ) return false;
		var facing = Rotation.FromYaw( EyeAngles.yaw ).Forward;
		return facing.Dot( toViewer.Normal ) < -0.25f;
	}

	/// <summary>Каждый кадр на всех машинах: настройки действий, имя и строка состояния в карточке.</summary>
	void UpdatePersonInteract()
	{
		// Момент падения нужен и на чужих машинах (осмотр: "пульс не прощупывается")
		if ( Life != lastSeenLife )
		{
			if ( Life == LifeState.Down && lastSeenLife == LifeState.Alive && IsProxy )
				sinceDown = 0;
			lastSeenLife = Life;
		}

		if ( personInteract is null ) return;

		// После горячей перезагрузки кода в редакторе новые поля действий пустые: пересоздаём карточку
		if ( actBandage is null || actPush is null || !personInteract.IsValid() )
		{
			CreatePersonInteract();
			return;
		}

		bool alive = Life == LifeState.Alive;

		actRevive.HoldDuration = ReviveHoldTime;
		actBandage.HoldDuration = BandageHoldTime;
		actBandage.Cooldown = BandageCooldown;
		actUntie.HoldDuration = UntieHoldTime;
		actRestrain.HoldDuration = RestrainHoldTime;
		actRestrain.RequiredTag = RestrainTag ?? "";
		actPush.Cooldown = PushCooldown;

		personInteract.MaxDistance = PersonInteractDistance;
		personInteract.TargetOffset = alive
			? Vector3.Up * (EyeHeightFor( Stance ) * 0.8f)
			: Vector3.Up * 12f;

		// Имя и состояние в карточке: как их видит свой игрок на этой машине
		if ( !IsProxy ) return;

		var viewer = FindLocal( Scene );
		personInteract.ObjectName = UpperNameFor( viewer );

		bool knownToMe = viewer is not null && viewer.introducedTo.Contains( PersonKey );
		bool askedMe = viewer is not null && viewer.askedMyName.Contains( PersonKey );
		actIntroduce.Subtitle = askedMe ? "ОТВЕТИТЬ: НАЗВАТЬ СВОЁ ИМЯ" : knownToMe ? "НАПОМНИТЬ СВОЁ ИМЯ" : "НАЗВАТЬ СВОЁ ИМЯ";

		string status = BuildCardStatus( out int tone );
		if ( sinceCardFeedback < CardFeedbackTime && !string.IsNullOrEmpty( cardFeedback ) )
		{
			if ( string.IsNullOrEmpty( status ) ) status = cardFeedback;
			else if ( !status.Contains( cardFeedback ) ) status += " · " + cardFeedback;
			tone = Math.Max( tone, cardFeedbackTone );
		}
		else if ( askedMe )
		{
			status = string.IsNullOrEmpty( status ) ? "ЖДЁТ ВАШЕГО ИМЕНИ" : status + " · ЖДЁТ ВАШЕГО ИМЕНИ";
		}
		else if ( knownToMe && string.IsNullOrEmpty( status ) )
		{
			status = "ВЫ ЕМУ ПРЕДСТАВИЛИСЬ";
		}

		personInteract.Status = status;
		personInteract.StatusTone = tone;
	}

	/// <summary>Видимое состояние человека для карточки: ранен, руки вверх, связан, ведут.</summary>
	string BuildCardStatus( out int tone )
	{
		tone = 0;
		var parts = new List<string>( 3 );

		if ( Life == LifeState.Down )
		{
			parts.Add( sinceDown >= DyingDuration ? "БЕЗ ПРИЗНАКОВ ЖИЗНИ" : "РАНЕН, БЕЗ СОЗНАНИЯ" );
			tone = 2;
		}
		else if ( Life == LifeState.Alive && Health < MaxHealth * 0.6f )
		{
			parts.Add( "РАНЕН" );
			tone = 2;
		}

		if ( IsRestrained )
		{
			parts.Add( IsEscorted ? "СВЯЗАН · ЕГО ВЕДУТ" : "СВЯЗАН" );
			tone = Math.Max( tone, 2 );
		}
		else if ( HandsUp )
		{
			parts.Add( "РУКИ ВВЕРХ" );
		}

		return string.Join( " · ", parts );
	}

	/// <summary>Показать результат действия в карточке этого игрока (у своего игрока на этой машине).</summary>
	void SetCardFeedback( string text, int tone = 1 )
	{
		cardFeedback = text;
		cardFeedbackTone = tone;
		sinceCardFeedback = 0;
	}

	// =====================================================================
	//  Хост: действие над этим игроком прошло проверку
	// =====================================================================
	void OnPersonInteractHost( GameObject who, InteractAction act )
	{
		var by = who?.Components.Get<FpsPlayer>();
		if ( by is null || by == this ) return;

		switch ( act.ActionId )
		{
			case ActRevive:
				ReceiveRevive( by.GameObject.Id );
				break;

			case ActBandage:
				ReceiveBandage( by.GameObject.Id );
				break;

			case ActUntie:
				HostSetRestrained( false, Guid.Empty );
				break;

			case ActEscort:
				EscortedBy = by.GameObject.Id;
				break;

			case ActRelease:
				EscortedBy = Guid.Empty;
				break;

			case ActRestrain:
				HostSetRestrained( true, Guid.Empty );
				break;

			case ActIntroduce:
				ReceiveIntroduction( by.GameObject.Id );
				break;

			case ActBoost:
				var fwd = (WorldPosition - by.WorldPosition).WithZ( 0f );
				by.ReceiveBoost( fwd.Length > 0.01f ? fwd.Normal : Vector3.Zero );
				break;

			case ActPush:
				var dir = (WorldPosition - by.WorldPosition).WithZ( 0f );
				dir = dir.Length > 0.01f ? dir.Normal : by.WorldRotation.Forward;
				ReceivePush( dir );
				break;
		}

		// Событие для цели (её уведомление) и результат для нажавшего
		if ( act.ActionId is not (ActRevive or ActIntroduce or ActPush) )
			ReceivePersonEvent( by.GameObject.Id, act.ActionId );

		by.ConfirmPersonAction( GameObject.Id, act.ActionId );
	}

	/// <summary>У всех (после хоста) и у осматривающего (LocalOnly): эффекты для своего игрока.</summary>
	void OnPersonInteract( GameObject who, InteractAction act )
	{
		var by = who?.Components.Get<FpsPlayer>();
		if ( by is null || by.IsProxy ) return; // эффекты только у того, кто нажал

		switch ( act.ActionId )
		{
			case ActExamine:
				string cond = DescribeCondition();
				by.Notify( "ОСМОТР", UpperNameFor( by ) + ": " + cond, NoticeKind.Info, 6f );
				SetCardFeedback( cond, Life == LifeState.Alive && Health > MaxHealth * 0.6f ? 0 : 2 );
				break;

			case ActPush:
				by.AddCameraPunch( -3f, 0f, 4f );
				break;
		}
	}

	// =====================================================================
	//  Результат для нажавшего (выполняется у его владельца, вызывает хост)
	// =====================================================================
	[Rpc.Owner]
	public void ConfirmPersonAction( Guid targetPlayerId, string actionId )
	{
		if ( !FromHost ) return;

		var target = FindPlayer( Scene, targetPlayerId );
		if ( target is null ) return;

		string name = target.UpperNameFor( this );

		switch ( actionId )
		{
			case ActRevive:
				Notify( "МЕД", "ВЫ ПОДНЯЛИ: " + name, NoticeKind.Good, 3f );
				target.SetCardFeedback( "ПОДНЯТ" );
				break;

			case ActBandage:
				Notify( "МЕД", "ВЫ ПЕРЕВЯЗАЛИ: " + name, NoticeKind.Good, 3f );
				target.SetCardFeedback( "ПЕРЕВЯЗАН" );
				break;

			case ActUntie:
				Notify( "СТЯЖКИ", "ВЫ РАЗВЯЗАЛИ: " + name, NoticeKind.Good, 3f );
				target.SetCardFeedback( "РАЗВЯЗАН" );
				break;

			case ActEscort:
				Notify( "КОНВОЙ", "ВЫ ВЕДЁТЕ: " + name, NoticeKind.Info, 3f );
				target.SetCardFeedback( "ВЫ ЕГО ВЕДЁТЕ" );
				break;

			case ActRelease:
				Notify( "КОНВОЙ", "ВЫ ОТПУСТИЛИ: " + name, NoticeKind.Info, 3f );
				target.SetCardFeedback( "ОТПУЩЕН", 0 );
				break;

			case ActRestrain:
				Notify( "СТЯЖКИ", "ВЫ СВЯЗАЛИ: " + name, NoticeKind.Good, 3f );
				target.SetCardFeedback( "СВЯЗАН", 2 );
				break;

			case ActAskName:
				Notify( "ЗНАКОМСТВО", "ВЫ СПРОСИЛИ ИМЯ", NoticeKind.Info, 2.5f );
				target.SetCardFeedback( "ЖДЁТЕ ОТВЕТА", 0 );
				break;

			case ActIntroduce:
				introducedTo.Add( target.PersonKey );
				askedMyName.Remove( target.PersonKey );
				Notify( "ЗНАКОМСТВО", "ВЫ ПРЕДСТАВИЛИСЬ: " + name, NoticeKind.Info, 2.5f );
				target.SetCardFeedback( "ТЕПЕРЬ ЗНАЕТ ВАШЕ ИМЯ" );
				break;

			case ActBoost:
				target.SetCardFeedback( "ПОДСАДИЛ", 0 );
				break;

			case ActPush:
				target.SetCardFeedback( "ОТТОЛКНУТ", 0 );
				break;
		}
	}

	// =====================================================================
	//  Действия над этим игроком (выполняются у его владельца, вызывает хост)
	// =====================================================================
	[Rpc.Owner]
	void ReceiveIntroduction( Guid byPlayerId )
	{
		if ( !FromHost ) return;

		var by = FindPlayer( Scene, byPlayerId );
		if ( by is null ) return;

		bool isNew = knownPeople.Add( by.PersonKey );
		string name = (by.CharacterName ?? "").ToUpperInvariant();
		Notify( "ЗНАКОМСТВО", isNew ? "ВАМ ПРЕДСТАВИЛСЯ: " + name : name + " ПРЕДСТАВИЛСЯ СНОВА", NoticeKind.Good, 4f );
		by.SetCardFeedback( isNew ? "ПРЕДСТАВИЛСЯ ВАМ" : "НАПОМНИЛ ИМЯ" );

		// Если вы его не знали, а он вам представился, предложение представиться в ответ — в его карточке
		if ( !introducedTo.Contains( by.PersonKey ) )
			askedMyName.Add( by.PersonKey );
	}

	/// <summary>Событие для цели действия: уведомление со своей стороны.</summary>
	[Rpc.Owner]
	void ReceivePersonEvent( Guid byPlayerId, string actionId )
	{
		if ( !FromHost ) return;

		var by = FindPlayer( Scene, byPlayerId );
		string who = by is not null ? by.UpperNameFor( this ) : "КТО-ТО";

		switch ( actionId )
		{
			case ActBandage:
				Notify( "МЕД", "ВАС ПЕРЕВЯЗАЛ: " + who, NoticeKind.Good, 3.5f );
				break;

			case ActUntie:
				Notify( "СТЯЖКИ", "ВАС РАЗВЯЗАЛ: " + who, NoticeKind.Good, 3.5f );
				break;

			case ActEscort:
				Notify( "КОНВОЙ", "ВАС ВЕДЁТ: " + who, NoticeKind.Bad, 3.5f );
				break;

			case ActRelease:
				Notify( "КОНВОЙ", "ВАС ПЕРЕСТАЛИ ВЕСТИ", NoticeKind.Info, 3f );
				break;

			case ActRestrain:
				HandsUp = false;
				breakFreeProgress = 0f;
				Notify( "СТЯЖКИ", "ВАС СВЯЗАЛ: " + who, NoticeKind.Bad, 4f );
				AddCameraPunch( 3f, 0f, -4f );
				break;

			case ActAskName:
				if ( by is not null ) askedMyName.Add( by.PersonKey );
				Notify( "ЗНАКОМСТВО", who + " СПРАШИВАЕТ ВАШЕ ИМЯ", NoticeKind.Info, 5f );
				break;

			case ActBoost:
				AddCameraPunch( 5f, 0f, -8f );
				Notify( "ПОДСАДКА", who + " ОПЁРСЯ НА ВАС", NoticeKind.Info, 2f );
				break;
		}
	}

	[Rpc.Owner]
	void ReceiveBandage( Guid byPlayerId )
	{
		if ( !FromHost ) return;
		if ( Life != LifeState.Alive ) return;

		float cap = MaxHealth * BandageMaxFraction;
		if ( Health >= cap ) return;

		Heal( MathF.Min( BandageAmount, cap - Health ) );
	}

	[Rpc.Owner]
	public void ReceiveBoost( Vector3 forward )
	{
		if ( !FromHost ) return;
		if ( cc is null || IsDead || IsRestrained ) return;

		EndSlide();
		fastRunLatched = false;
		cc.Punch( Vector3.Up * BoostForce + forward.WithZ( 0f ) * 90f );
		AddCameraPunch( -4f, 0f, 6f );
	}

	[Rpc.Owner]
	void ReceivePush( Vector3 direction )
	{
		if ( !FromHost ) return;
		if ( cc is null || IsDead || IsClimbing ) return;

		// Сбиваем бег и слайд, толкаем в сторону и немного вверх (иначе трение сразу гасит толчок)
		EndSlide();
		fastRunLatched = false;

		var push = direction.WithZ( 0f ).Normal * PushForce + Vector3.Up * 60f;
		cc.Punch( push );

		AddShake( 0.25f );
		AddCameraPunch( 4f, direction.Dot( WorldRotation.Right ) * 3f, -6f );
	}

	/// <summary>Что видно при осмотре: по синхронизированным здоровью, выносливости, стойке и состоянию.</summary>
	string DescribeCondition()
	{
		string state;
		if ( Life != LifeState.Alive )
		{
			bool flat = sinceDown >= DyingDuration;
			state = flat ? "НЕ ДЫШИТ, ПУЛЬС НЕ ПРОЩУПЫВАЕТСЯ" : "БЕЗ СОЗНАНИЯ, ПУЛЬС СЛАБЫЙ И ЧАСТЫЙ";
		}
		else
		{
			float hp = Health / MathF.Max( MaxHealth, 1f );
			state = hp > 0.9f ? "ВИДИМЫХ РАНЕНИЙ НЕТ"
				: hp > 0.6f ? "ЛЁГКИЕ РАНЕНИЯ"
				: hp > 0.3f ? "РАНЕН, НА ОДЕЖДЕ КРОВЬ"
				: "ТЯЖЕЛО РАНЕН, ЕДВА ДЕРЖИТСЯ";

			if ( Stamina / MathF.Max( MaxStamina, 1f ) < 0.25f )
				state += ", ТЯЖЕЛО ДЫШИТ";
		}

		if ( IsRestrained ) state += IsEscorted ? ", РУКИ СВЯЗАНЫ, ЕГО ВЕДУТ" : ", РУКИ СВЯЗАНЫ";
		else if ( HandsUp ) state += ", ДЕРЖИТ РУКИ ВВЕРХУ";

		return state;
	}
}
