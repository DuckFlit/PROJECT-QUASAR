using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

/// <summary>
/// Взаимодействие игроков друг с другом (механика и отыгрыш).
///
/// На каждом игроке локально создаётся Interactable "человек" с действиями:
///  - ПОДНЯТЬ (удержание, когда лежит) — хост → владелец лежащего: ReceiveRevive;
///  - ОСМОТРЕТЬ — только у смотрящего: состояние по синхронизированным HP/стойке/пульсу;
///  - ПРЕДСТАВИТЬСЯ — хост → владелец цели: запоминает имя представившегося;
///  - ОТТОЛКНУТЬ — хост → владелец цели: толчок в сторону от толкающего.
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

	public const int MaxNameLength = 32;
	public const string StrangerName = "НЕЗНАКОМЕЦ";

	// ================= Состояние =================
	/// <summary>Имя персонажа (отыгрыш). Задаёт владелец.</summary>
	[Sync] public string CharacterName { get; set; }

	/// <summary>Кого этот игрок знает по имени (ключи PersonKey). Только у владельца.</summary>
	readonly HashSet<Guid> knownPeople = new();

	Interactable personInteract;
	InteractAction actRevive, actExamine, actIntroduce, actPush;
	LifeState lastSeenLife = LifeState.Alive;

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

	/// <summary>Свой игрок на этой машине.</summary>
	public static FpsPlayer FindLocal( Scene scene )
	{
		return scene?.GetAllComponents<FpsPlayer>().FirstOrDefault( p => !p.IsProxy && p.localReady );
	}

	public static FpsPlayer FindPlayer( Scene scene, Guid playerObjectId )
	{
		return scene?.Directory.FindByGuid( playerObjectId )?.Components.Get<FpsPlayer>();
	}

	// =====================================================================
	//  Карточка "человек"
	// =====================================================================
	void CreatePersonInteract()
	{
		actRevive = new InteractAction
		{
			Type = InteractionType.Use,
			ActionId = "person.revive",
			Title = "ПОДНЯТЬ",
			Subtitle = "ОКАЗАТЬ ПОМОЩЬ",
			Icon = "medical_services",
			HoldToInteract = true,
			HoldDuration = ReviveHoldTime
		};

		actExamine = new InteractAction
		{
			Type = InteractionType.Inspect,
			ActionId = "person.examine",
			Title = "ОСМОТРЕТЬ",
			Subtitle = "СОСТОЯНИЕ",
			Icon = "visibility",
			LocalOnly = true,
			Cooldown = 1f
		};

		actIntroduce = new InteractAction
		{
			Type = InteractionType.Use,
			ActionId = "person.introduce",
			Title = "ПРЕДСТАВИТЬСЯ",
			Subtitle = "НАЗВАТЬ СВОЁ ИМЯ",
			Icon = "badge",
			Cooldown = 3f
		};

		actPush = new InteractAction
		{
			Type = InteractionType.Use,
			ActionId = "person.push",
			Title = "ОТТОЛКНУТЬ",
			Subtitle = "С ДОРОГИ",
			Icon = "back_hand",
			Cooldown = PushCooldown
		};

		// Создаётся на каждой машине одинаково (единственный Interactable на объекте игрока),
		// поэтому по сети он находится по Id игрока и номеру 0.
		personInteract = Components.Create<Interactable>();
		personInteract.ObjectName = StrangerName;
		personInteract.UseHighlight = false;
		personInteract.MaxDistance = PersonInteractDistance;
		personInteract.RequireLineOfSight = true;
		personInteract.AllowConeAssist = true;
		personInteract.Priority = 10;
		personInteract.Actions = new List<InteractAction> { actRevive, actExamine, actIntroduce, actPush };

		personInteract.InteractedHost += OnPersonInteractHost;
		personInteract.Interacted += OnPersonInteract;

		UpdatePersonInteract();
	}

	/// <summary>Каждый кадр на всех машинах: какие действия доступны, имя в карточке, точка прицеливания.</summary>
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

		bool alive = Life == LifeState.Alive;
		bool down = Life == LifeState.Down;

		actRevive.Enabled = AllowRevive && down;
		actRevive.HoldDuration = ReviveHoldTime;
		actExamine.Enabled = true;
		actIntroduce.Enabled = alive;
		actPush.Enabled = AllowPush && alive && Stance != PlayerStance.Prone && !IsClimbing;
		actPush.Cooldown = PushCooldown;

		personInteract.MaxDistance = PersonInteractDistance;
		personInteract.TargetOffset = alive
			? Vector3.Up * (EyeHeightFor( Stance ) * 0.8f)
			: Vector3.Up * 12f;

		// Имя в карточке: как его знает свой игрок на этой машине
		if ( IsProxy )
		{
			var viewer = FindLocal( Scene );
			string name = NameFor( viewer ).ToUpperInvariant();
			personInteract.ObjectName = down ? name + " · РАНЕН" : name;
		}
	}

	/// <summary>Хост: действие прошло проверку. who = объект игрока, который нажал.</summary>
	void OnPersonInteractHost( GameObject who, InteractAction act )
	{
		var by = who?.Components.Get<FpsPlayer>();
		if ( by is null || by == this ) return;

		switch ( act.ActionId )
		{
			case "person.revive":
				ReceiveRevive( by.GameObject.Id );
				break;

			case "person.introduce":
				ReceiveIntroduction( by.GameObject.Id );
				by.SendNotice( "ЗНАКОМСТВО", "ВЫ ПРЕДСТАВИЛИСЬ", (int)NoticeKind.Info, 2.5f );
				break;

			case "person.push":
				var dir = (WorldPosition - by.WorldPosition).WithZ( 0f );
				dir = dir.Length > 0.01f ? dir.Normal : by.WorldRotation.Forward;
				ReceivePush( dir );
				break;
		}
	}

	/// <summary>У всех (после хоста) и у осматривающего (LocalOnly): эффекты для своего игрока.</summary>
	void OnPersonInteract( GameObject who, InteractAction act )
	{
		var by = who?.Components.Get<FpsPlayer>();
		if ( by is null || by.IsProxy ) return; // эффекты только у того, кто нажал

		switch ( act.ActionId )
		{
			case "person.examine":
				by.Notify( "ОСМОТР", NameFor( by ).ToUpperInvariant() + ": " + DescribeCondition(), NoticeKind.Info, 5f );
				break;

			case "person.push":
				by.AddCameraPunch( -3f, 0f, 4f );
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
		if ( Life != LifeState.Alive )
		{
			bool flat = sinceDown >= DyingDuration;
			return flat ? "НЕ ДЫШИТ, ПУЛЬС НЕ ПРОЩУПЫВАЕТСЯ" : "БЕЗ СОЗНАНИЯ, ПУЛЬС СЛАБЫЙ И ЧАСТЫЙ";
		}

		float hp = Health / MathF.Max( MaxHealth, 1f );
		string state = hp > 0.9f ? "ВИДИМЫХ РАНЕНИЙ НЕТ"
			: hp > 0.6f ? "ЛЁГКИЕ РАНЕНИЯ"
			: hp > 0.3f ? "РАНЕН, НА ОДЕЖДЕ КРОВЬ"
			: "ТЯЖЕЛО РАНЕН, ЕДВА ДЕРЖИТСЯ";

		if ( Stamina / MathF.Max( MaxStamina, 1f ) < 0.25f )
			state += ", ТЯЖЕЛО ДЫШИТ";

		return state;
	}
}
