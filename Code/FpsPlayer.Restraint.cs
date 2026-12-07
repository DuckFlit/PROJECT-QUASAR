using System;
using Sandbox;

/// <summary>
/// Руки вверх, стяжки и конвой.
///
/// HandsUp — пишет владелец (клавиша Surrender, по умолчанию H): медленнее, без бега, оружие нельзя.
/// IsRestrained / EscortedBy — пишет только хост (SyncFlags.FromHost), по действиям из карточки:
///  - связанный: медленно, без бега, прыжков, перелазок, оружия и взаимодействий;
///    может вырваться, удерживая "Use" BreakFreeTime секунд (хост проверяет, что прошло достаточно);
///  - ведомый: его движение (у владельца) идёт за конвоиром, свой ввод не действует.
/// Хост сам снимает конвой, если конвоир упал, связан, вышел или отошёл дальше EscortBreakDistance,
/// и снимает стяжки при возрождении.
/// Позы рук у модели (вверх / за спиной) — IK цитизена на каждой машине по синхронизированному состоянию.
/// </summary>
public sealed partial class FpsPlayer
{
	// ================= Настройки =================
	[Property, Group( "Roleplay" )] public bool AllowSurrender { get; set; } = true;
	[Property, Group( "Roleplay" )] public string SurrenderAction { get; set; } = "Surrender";
	[Property, Group( "Roleplay" ), Range( 0.2f, 1f )] public float HandsUpSpeedScale { get; set; } = 0.7f;

	[Property, Group( "Roleplay" )] public bool AllowRestrain { get; set; } = true;

	/// <summary>Тег, нужный, чтобы связывать (например "police"). Пусто = может любой.</summary>
	[Property, Group( "Roleplay" )] public string RestrainTag { get; set; } = "";
	[Property, Group( "Roleplay" ), Range( 0.5f, 10f )] public float RestrainHoldTime { get; set; } = 2.5f;
	[Property, Group( "Roleplay" ), Range( 0.5f, 10f )] public float UntieHoldTime { get; set; } = 2f;
	[Property, Group( "Roleplay" ), Range( 0.1f, 1f )] public float RestrainedSpeedScale { get; set; } = 0.55f;

	/// <summary>Сколько держать "Use", чтобы вырваться из стяжек. 0 = вырваться нельзя.</summary>
	[Property, Group( "Roleplay" ), Range( 0f, 60f )] public float BreakFreeTime { get; set; } = 10f;

	[Property, Group( "Roleplay" )] public bool AllowEscort { get; set; } = true;
	[Property, Group( "Roleplay" ), Range( 24f, 120f )] public float EscortDistance { get; set; } = 42f;
	[Property, Group( "Roleplay" ), Range( 100f, 600f )] public float EscortBreakDistance { get; set; } = 260f;

	// ================= Состояние =================
	/// <summary>Руки подняты (сдаётся). Пишет владелец.</summary>
	[Sync] public bool HandsUp { get; private set; }

	/// <summary>Руки связаны. Пишет только хост.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsRestrained { get; private set; }

	/// <summary>Id объекта игрока, который ведёт этого. Пишет только хост.</summary>
	[Sync( SyncFlags.FromHost )] public Guid EscortedBy { get; private set; }

	public bool IsEscorted => EscortedBy != Guid.Empty;

	/// <summary>Ведёт ли этот игрок кого-то (по синхронизированным данным, верно на любой машине).</summary>
	public bool IsEscorting
	{
		get
		{
			foreach ( var p in Scene.GetAllComponents<FpsPlayer>() )
				if ( p != this && p.EscortedBy == GameObject.Id ) return true;
			return false;
		}
	}

	/// <summary>0..1 — прогресс попытки вырваться (у своего игрока, для HUD).</summary>
	public float BreakFreeProgress => breakFreeProgress;

	public bool SurrenderKeyAvailable => surrenderActionOk;

	float breakFreeProgress;
	bool surrenderActionOk;
	TimeSince hostSinceRestrained;
	TimeSince sinceBreakRequest = 999f;
	bool lastRestrainedSeen;
	Guid lastEscortSeen;

	// =====================================================================
	//  Владелец
	// =====================================================================
	void InitRestraintInput()
	{
		surrenderActionOk = ActionExists( SurrenderAction );
		if ( AllowSurrender && !surrenderActionOk )
			Log.Warning( "[FpsPlayer] Нет действия '" + SurrenderAction + "' в Project Settings → Input. Руки вверх отключены." );
	}

	/// <summary>Каждый кадр у своего игрока: руки вверх, попытка вырваться, реакция на смену состояния.</summary>
	void UpdateRestraintOwner( float dt )
	{
		// Смена состояния, о которой не было события (например, хост снял конвой по дистанции)
		if ( lastRestrainedSeen != IsRestrained )
		{
			if ( !IsRestrained && lastRestrainedSeen && Life == LifeState.Alive )
				Notify( "СТЯЖКИ", "РУКИ СВОБОДНЫ", NoticeKind.Good, 2.5f );
			lastRestrainedSeen = IsRestrained;
			breakFreeProgress = 0f;
		}

		if ( lastEscortSeen != EscortedBy )
		{
			if ( EscortedBy == Guid.Empty && lastEscortSeen != Guid.Empty && IsRestrained )
				Notify( "КОНВОЙ", "ВАС БОЛЬШЕ НЕ ВЕДУТ", NoticeKind.Info, 2.5f );
			lastEscortSeen = EscortedBy;
		}

		if ( IsDead || IsRestrained )
		{
			if ( HandsUp ) HandsUp = false;
		}
		else if ( AllowSurrender && surrenderActionOk && !LockInput && Input.Pressed( SurrenderAction ) )
		{
			HandsUp = !HandsUp;
			if ( HandsUp ) fastRunLatched = false;
			Notify( "ПОЗА", HandsUp ? "РУКИ ВВЕРХ" : "РУКИ ОПУЩЕНЫ", NoticeKind.Info, 1.5f );
		}

		// Вырваться: удерживать "Use"
		if ( IsRestrained && !IsDead && BreakFreeTime > 0f && !LockInput && Input.Down( "Use" ) )
		{
			float time = BreakFreeTime * (IsEscorted ? 1.5f : 1f);
			breakFreeProgress = MathF.Min( 1f, breakFreeProgress + dt / time );

			if ( breakFreeProgress >= 1f && sinceBreakRequest > 1f )
			{
				sinceBreakRequest = 0;
				breakFreeProgress = 0f;
				RequestBreakFree();
			}
		}
		else
		{
			breakFreeProgress = MathF.Max( 0f, breakFreeProgress - dt * 0.35f );
		}
	}

	/// <summary>Движение ведомого: вместо своего ввода идём к точке перед конвоиром.</summary>
	void ApplyEscortMovement()
	{
		if ( !IsEscorted ) return;

		var esc = FindPlayer( Scene, EscortedBy );
		if ( esc is null ) return;

		var fwd = Rotation.FromYaw( esc.EyeAngles.yaw ).Forward;
		var goal = esc.WorldPosition + fwd * EscortDistance;
		var to = (goal - WorldPosition).WithZ( 0f );
		float d = to.Length;

		if ( d < 4f )
		{
			wishVelocity = Vector3.Zero;
			moveSpeedCap = 0f;
			return;
		}

		float speed = MathF.Min( d * 7f, RunSpeed * 1.1f );
		wishVelocity = to / d * speed;
		moveSpeedCap = speed;
	}

	// =====================================================================
	//  Хост
	// =====================================================================
	void HostSetRestrained( bool on, Guid escort )
	{
		IsRestrained = on;
		EscortedBy = on ? escort : Guid.Empty;
		if ( on ) hostSinceRestrained = 0;
	}

	/// <summary>Владелец возродился: новое тело не связано и никуда не ведётся.</summary>
	[Rpc.Host]
	void HostOnRespawned()
	{
		if ( Rpc.Calling && Rpc.Caller is not null && GameObject.Network.Active && Rpc.Caller.Id != GameObject.Network.OwnerId )
			return;

		if ( IsRestrained || IsEscorted )
			HostSetRestrained( false, Guid.Empty );
	}

	[Rpc.Host]
	void RequestBreakFree()
	{
		// Только владелец за себя
		if ( Rpc.Calling && Rpc.Caller is not null && GameObject.Network.Active && Rpc.Caller.Id != GameObject.Network.OwnerId )
			return;

		if ( !IsRestrained || IsDead || BreakFreeTime <= 0f ) return;

		// Защита от подмены: прошло не меньше времени, чем нужно держать (с запасом на задержку)
		if ( hostSinceRestrained < BreakFreeTime * 0.8f )
		{
			Log.Info( $"[Interact] {GameObject.Name}: слишком ранняя попытка вырваться ({hostSinceRestrained.Relative:F1} с)" );
			return;
		}

		var escort = FindPlayer( Scene, EscortedBy );
		HostSetRestrained( false, Guid.Empty );

		SendNotice( "СТЯЖКИ", "ВЫ ВЫРВАЛИСЬ", (int)NoticeKind.Good, 3f );
		escort?.SendNotice( "КОНВОЙ", "ЗАДЕРЖАННЫЙ ВЫРВАЛСЯ", (int)NoticeKind.Bad, 3f );
	}

	/// <summary>Хост, каждый кадр для каждого игрока: снять стяжки и конвой, когда они больше не имеют смысла.</summary>
	void UpdateRestraintHost()
	{
		if ( Networking.IsActive && !Networking.IsHost ) return;

		if ( Life == LifeState.Respawning && (IsRestrained || IsEscorted) )
		{
			HostSetRestrained( false, Guid.Empty );
			return;
		}

		if ( !IsEscorted ) return;

		var esc = FindPlayer( Scene, EscortedBy );
		bool broken = !IsRestrained || Life != LifeState.Alive || esc is null || esc.IsDead || esc.IsRestrained
			|| esc.WorldPosition.Distance( WorldPosition ) > EscortBreakDistance;

		if ( broken )
		{
			EscortedBy = Guid.Empty;
			if ( esc is not null && esc != this && IsRestrained )
				esc.SendNotice( "КОНВОЙ", "ВЫ БОЛЬШЕ НЕ ВЕДЁТЕ ЗАДЕРЖАННОГО", (int)NoticeKind.Info, 2.5f );
		}
	}

	// =====================================================================
	//  Поза рук у модели (на каждой машине)
	// =====================================================================
	GameObject ikLeft, ikRight;
	int handPose = -1;

	void UpdateHandPose()
	{
		if ( anim is null || !Body.IsValid() ) return;

		// 0 = обычная, 1 = руки вверх, 2 = за спиной
		int pose = Life != LifeState.Alive ? 0 : IsRestrained ? 2 : HandsUp ? 1 : 0;
		if ( pose == handPose ) return;
		handPose = pose;

		if ( pose == 0 )
		{
			anim.IkLeftHand = null;
			anim.IkRightHand = null;
			return;
		}

		ikLeft ??= CreateIkTarget( "IK Left Hand" );
		ikRight ??= CreateIkTarget( "IK Right Hand" );

		if ( pose == 1 )
		{
			// Ладони вперёд над плечами
			ikLeft.LocalPosition = new Vector3( 4f, 13f, 74f );
			ikRight.LocalPosition = new Vector3( 4f, -13f, 74f );
			ikLeft.LocalRotation = Rotation.From( -80f, 0f, -90f );
			ikRight.LocalRotation = Rotation.From( -80f, 0f, 90f );
		}
		else
		{
			// Кисти сведены за спиной на пояснице
			ikLeft.LocalPosition = new Vector3( -9f, 3f, 38f );
			ikRight.LocalPosition = new Vector3( -9f, -3f, 38f );
			ikLeft.LocalRotation = Rotation.From( 0f, 180f, -90f );
			ikRight.LocalRotation = Rotation.From( 0f, 180f, 90f );
		}

		anim.IkLeftHand = ikLeft;
		anim.IkRightHand = ikRight;
	}

	GameObject CreateIkTarget( string name )
	{
		// Дочерний объект тела: тело NetworkMode.Never, поэтому цели IK тоже только локальные
		var go = new GameObject( true, name );
		go.Parent = Body.GameObject;
		go.NetworkMode = NetworkMode.Never;
		return go;
	}
}
