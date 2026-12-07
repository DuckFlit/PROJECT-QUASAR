using System;
using System.Collections.Generic;
using Sandbox;

/// <summary>
/// Сетевая дверь (люк, ворота, калитка). Пример объекта, состояние которого решает хост.
///
/// Как собрать: объект-петля (на оси вращения) с этим компонентом, NetworkMode = Object
/// (в инспекторе: Network → Object). Внутри дочерний объект с моделью и коллайдером, сдвинутый от петли.
/// Interactable добавляется сам, действия задаёт дверь.
///
/// Открыть/закрыть: хост меняет [Sync] IsOpen, поворот считает хост, клиенты получают его по сети.
/// Запереть/отпереть: только игрок с тегом KeyTag (например "key_kpp", "police"), и только закрытую.
/// Открывается от игрока (OpenAwayFromUser), как в большинстве шутеров.
/// </summary>
[Title( "Door" ), Category( "Quasar" ), Icon( "door_front" )]
public sealed class InteractableDoor : Component
{
	[Property, Group( "Door" )] public string DoorName { get; set; } = "ДВЕРЬ";
	[Property, Group( "Door" ), Range( 10f, 180f )] public float OpenAngle { get; set; } = 95f;
	[Property, Group( "Door" ), Range( 0.1f, 3f )] public float OpenTime { get; set; } = 0.55f;

	/// <summary>Открывать в сторону от игрока (иначе всегда в одну сторону, OpenAngle со знаком).</summary>
	[Property, Group( "Door" )] public bool OpenAwayFromUser { get; set; } = true;

	/// <summary>Середина створки относительно петли, в локальных координатах (куда смотреть, чтобы взаимодействовать).</summary>
	[Property, Group( "Door" )] public Vector3 CenterOffset { get; set; } = new Vector3( 0f, 24f, 48f );

	// ================= Замок =================
	/// <summary>Тег игрока, который может запирать и отпирать. Пусто = замка нет.</summary>
	[Property, Group( "Lock" )] public string KeyTag { get; set; } = "";
	[Property, Group( "Lock" )] public bool StartLocked { get; set; } = false;

	// ================= Звуки =================
	[Property, Group( "Sound" )] public SoundEvent OpenSound { get; set; }
	[Property, Group( "Sound" )] public SoundEvent CloseSound { get; set; }
	[Property, Group( "Sound" )] public SoundEvent LockSound { get; set; }

	// ================= Состояние (решает хост) =================
	[Sync] public bool IsOpen { get; set; }
	[Sync] public bool IsLocked { get; set; }

	/// <summary>В какую сторону открыта: 1 или -1.</summary>
	[Sync] public float OpenSide { get; set; } = 1f;

	Interactable interact;
	InteractAction actToggle;
	InteractAction actLock;
	Rotation closedRotation;
	float openT;
	bool lastOpen, lastLocked, stateSeen;

	protected override void OnStart()
	{
		closedRotation = LocalRotation;

		interact = Components.Get<Interactable>();
		if ( interact is null )
		{
			// Создаётся на каждой машине своя (не уходит в снимок сцены для подключившихся)
			interact = Components.Create<Interactable>();
			interact.Flags |= ComponentFlags.NotNetworked;
		}
		interact.ObjectName = DoorName;
		interact.AllowConeAssist = false;
		interact.RequireLineOfSight = true;

		actToggle = new InteractAction
		{
			Type = InteractionType.Door,
			ActionId = "door.toggle",
			Title = "ОТКРЫТЬ",
			LockedSubtitle = "ЗАПЕРТО",
			Cooldown = 0.3f
		};

		actLock = new InteractAction
		{
			Type = InteractionType.Use,
			ActionId = "door.lock",
			Title = "ЗАПЕРЕТЬ",
			Icon = "key",
			HoldToInteract = true,
			HoldDuration = 0.8f,
			WhenRequirementFails = RequirementMode.Hide,
			Cooldown = 0.5f
		};

		interact.Actions = new List<InteractAction> { actToggle, actLock };
		interact.InteractedHost += OnHostInteract;

		if ( !IsProxy )
			IsLocked = StartLocked;

		if ( Networking.IsActive && !GameObject.Network.Active )
			Log.Warning( $"[Door] '{GameObject.Name}' не сетевой объект: у других игроков дверь не откроется. Поставь Network Mode = Object." );

		UpdateActions();
	}

	void OnHostInteract( GameObject who, InteractAction act )
	{
		if ( act == actToggle )
		{
			if ( IsLocked && !IsOpen ) return;

			if ( !IsOpen && OpenAwayFromUser && who is not null )
			{
				// Створка вытянута по локальной +Y, её нормаль = Forward закрытой двери.
				// Поворот на +yaw уводит +Y в сторону -Forward, поэтому игроку со стороны +Forward нужен +yaw.
				var parentRot = GameObject.Parent?.WorldRotation ?? Rotation.Identity;
				var normal = (parentRot * closedRotation).Forward;
				float side = Vector3.Dot( who.WorldPosition - WorldPosition, normal );
				OpenSide = side >= 0f ? 1f : -1f;
			}

			IsOpen = !IsOpen;
		}
		else if ( act == actLock )
		{
			if ( IsOpen ) return;
			IsLocked = !IsLocked;
		}
	}

	protected override void OnUpdate()
	{
		UpdateActions();
		PlayStateSounds();

		// Поворот считает владелец (хост). Остальные получают его вместе с позицией объекта.
		if ( IsProxy && GameObject.Network.Active ) return;

		float target = IsOpen ? 1f : 0f;
		openT = MathX.Approach( openT, target, Time.Delta / MathF.Max( OpenTime, 0.05f ) );

		// Плавный разгон и торможение створки
		float e = openT * openT * (3f - 2f * openT);
		LocalRotation = closedRotation * Rotation.FromYaw( OpenAngle * OpenSide * e );
	}

	void UpdateActions()
	{
		if ( interact is null ) return;

		interact.ObjectName = DoorName;
		interact.TargetOffset = WorldRotation * CenterOffset;

		actToggle.Title = IsOpen ? "ЗАКРЫТЬ" : "ОТКРЫТЬ";
		actToggle.IsLocked = IsLocked && !IsOpen;

		bool hasLock = !string.IsNullOrWhiteSpace( KeyTag );
		actLock.Enabled = hasLock && !IsOpen;
		actLock.RequiredTag = KeyTag;
		actLock.Title = IsLocked ? "ОТПЕРЕТЬ" : "ЗАПЕРЕТЬ";
	}

	/// <summary>Звуки по смене состояния: у всех одинаково, в том числе у подключившихся позже (без звука).</summary>
	void PlayStateSounds()
	{
		if ( !stateSeen )
		{
			stateSeen = true;
			lastOpen = IsOpen;
			lastLocked = IsLocked;
			openT = IsOpen ? 1f : 0f;
			return;
		}

		var pos = WorldPosition + WorldRotation * CenterOffset;

		if ( IsOpen != lastOpen )
		{
			lastOpen = IsOpen;
			var snd = IsOpen ? OpenSound : CloseSound;
			if ( snd is not null ) Sound.Play( snd, pos );
		}

		if ( IsLocked != lastLocked )
		{
			lastLocked = IsLocked;
			if ( LockSound is not null ) Sound.Play( LockSound, pos );
		}
	}
}
