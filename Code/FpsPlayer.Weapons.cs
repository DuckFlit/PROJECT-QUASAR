using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Citizen;

/// <summary>
/// Оружие у игрока: снаряжение, смена, ввод, сеть.
///
/// Компоненты Weapon создаются на каждой машине локально (не сетевые) по одному и тому же снаряжению.
/// По сети идёт только: [Sync] ActiveWeapon (что в руках), [Sync] WeaponAiming и события выстрела/перезарядки
/// от владельца ([Rpc.Broadcast]) — другим для звука, вспышки, трассера и анимации тела.
/// Попадание и урон — стадия 2 (OnWeaponHitscan, решение будет у хоста).
///
/// Руки вверх, стяжки, переноска предмета (BlockWeapon), смерть — оружие убирается и не стреляет.
/// </summary>
public sealed partial class FpsPlayer
{
	// ================= Настройки =================
	/// <summary>Снаряжение (по порядку: Slot1, Slot2...). Пусто = DefaultLoadout.</summary>
	[Property, Group( "Weapons" )] public List<WeaponResource> Loadout { get; set; } = new();

	/// <summary>Пути снаряжения по умолчанию, если Loadout пуст.</summary>
	[Property, Group( "Weapons" )] public List<string> DefaultLoadout { get; set; } = new() { "gear/weapons/m4a1.weapon", "gear/weapons/mp5.weapon" };

	/// <summary>Перезарядка на бегу (MWII). Выключено = бег отменяет перезарядку (MW2019).</summary>
	[Property, Group( "Weapons" )] public bool AllowSprintReload { get; set; } = false;

	/// <summary>Нажатие спуска с пустым магазином сразу начинает перезарядку.</summary>
	[Property, Group( "Weapons" )] public bool AutoReload { get; set; } = true;

	/// <summary>Общий множитель отдачи на сервере.</summary>
	[Property, Group( "Weapons" ), Range( 0f, 3f )] public float RecoilScale { get; set; } = 1f;

	/// <summary>Чувствительность в прицеле относительно обычной, с поправкой на зум (1 = как MW "relative").</summary>
	[Property, Group( "Weapons" ), Range( 0.2f, 2f )] public float AdsSensitivity { get; set; } = 1f;

	[Property, Group( "Weapons" )] public string FireModeAction { get; set; } = "FireMode";

	// ================= Сеть =================
	/// <summary>Номер оружия в руках (-1 = пустые руки). Пишет владелец.</summary>
	[Sync] public int ActiveWeapon { get; private set; } = -1;

	/// <summary>Целится (для анимации тела у других). Пишет владелец.</summary>
	[Sync] public bool WeaponAiming { get; private set; }

	// ================= Состояние =================
	/// <summary>Запретить оружие (например, пока в руках переносимый предмет).</summary>
	public bool BlockWeapon { get; set; }

	public bool IsOnGround => IsProxy ? NetHas( NetMove.Grounded ) : (cc?.IsOnGround ?? false);

	readonly List<Weapon> weapons = new();
	public IReadOnlyList<Weapon> Weapons => weapons;

	/// <summary>Оружие в руках на этой машине (или null).</summary>
	public Weapon CurrentWeapon => ActiveWeapon >= 0 && ActiveWeapon < weapons.Count ? weapons[ActiveWeapon] : null;

	int shownWeapon = -1;     // что сейчас показано на этой машине
	int wantedWeapon = 0;     // что игрок хочет держать (у владельца)
	bool fireModeActionOk;
	GameObject weaponsRoot;

	/// <summary>0..1 — прицел текущего оружия (у владельца), для камеры и скорости.</summary>
	public float AimBlend => !IsProxy ? (CurrentWeapon?.AimDelta ?? 0f) : (WeaponAiming ? 1f : 0f);

	/// <summary>Множитель FOV от прицела.</summary>
	public float WeaponFovScale => CurrentWeapon is { } w ? MathX.Lerp( 1f, w.Data.AdsFovScale, w.AimDelta ) : 1f;

	/// <summary>Множитель чувствительности от прицела (по зуму).</summary>
	public float WeaponLookScale => CurrentWeapon is { } w ? MathX.Lerp( 1f, w.Data.AdsFovScale * AdsSensitivity, w.AimDelta ) : 1f;

	/// <summary>Множитель скорости от оружия в руках и прицела.</summary>
	public float WeaponSpeedScale => CurrentWeapon is { IsOut: true } w ? w.Data.MoveScale * MathX.Lerp( 1f, w.Data.AdsMoveScale, w.AimDelta ) : 1f;

	// =====================================================================
	//  Создание
	// =====================================================================
	void EnsureWeapons()
	{
		if ( weapons.Count > 0 || !Body.IsValid() ) return;

		var list = new List<WeaponResource>();
		if ( Loadout is { Count: > 0 } )
		{
			foreach ( var w in Loadout )
				if ( w is not null ) list.Add( w );
		}
		else
		{
			foreach ( var path in DefaultLoadout ?? new() )
			{
				var res = ResourceLibrary.Get<WeaponResource>( path );
				if ( res is not null ) list.Add( res );
				else Log.Warning( "[Weapons] Не найдено оружие: " + path );
			}
		}

		weaponsRoot = new GameObject( true, "Weapons" );
		weaponsRoot.Parent = GameObject;
		weaponsRoot.NetworkMode = NetworkMode.Never;
		weaponsRoot.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		for ( int i = 0; i < list.Count; i++ )
		{
			var go = new GameObject( true, list[i].ShortName );
			go.Parent = weaponsRoot;
			go.NetworkMode = NetworkMode.Never;
			var w = go.Components.Create<Weapon>();
			w.Flags |= ComponentFlags.NotNetworked;
			w.Setup( this, list[i], i );
			weapons.Add( w );
		}
	}

	void InitWeaponInput()
	{
		fireModeActionOk = ActionExists( FireModeAction );
		if ( !fireModeActionOk )
			Log.Warning( "[FpsPlayer] Нет действия '" + FireModeAction + "' в Project Settings → Input. Смена режима огня отключена." );
	}

	/// <summary>Новое снаряжение после возрождения: полные магазины.</summary>
	void ResetWeaponsAfterRespawn()
	{
		foreach ( var w in weapons )
		{
			w.ForceUnequip();
			w.Setup( this, w.Data, w.Index );
		}

		shownWeapon = -1;
		ActiveWeapon = -1;
	}

	// =====================================================================
	//  Каждый кадр
	// =====================================================================
	/// <summary>На всех машинах: показать то оружие, что в руках по сети, и анимацию тела.</summary>
	void UpdateWeaponsShared()
	{
		EnsureWeapons();
		if ( !IsProxy ) return;

		int want = ActiveWeapon;
		if ( want == shownWeapon ) return;

		if ( shownWeapon >= 0 && shownWeapon < weapons.Count )
			weapons[shownWeapon].ForceUnequip();

		shownWeapon = want;
		if ( want >= 0 && want < weapons.Count )
			weapons[want].Equip( local: false );
	}

	/// <summary>У владельца: ввод, смена оружия, логика текущего.</summary>
	void UpdateWeaponsOwner( float dt )
	{
		if ( weapons.Count == 0 ) return;

		// Мёртвым и с занятыми руками оружие не держим
		bool handsBusy = IsDead || HandsUp || IsRestrained;
		if ( handsBusy )
		{
			var cur = CurrentWeapon;
			if ( cur is not null && cur.IsOut )
			{
				if ( IsDead ) cur.ForceUnequip();
				else cur.BeginHolster();
			}

			if ( cur is null || !cur.IsOut )
			{
				ActiveWeapon = -1;
				shownWeapon = -1;
			}

			WeaponAiming = false;
			UpdateCurrentWeapon( dt );
			return;
		}

		if ( !LockInput )
		{
			for ( int i = 0; i < Math.Min( weapons.Count, 9 ); i++ )
			{
				if ( !Input.Pressed( "Slot" + (i + 1) ) ) continue;
				// Повторное нажатие того же слота — убрать оружие
				wantedWeapon = wantedWeapon == i && ActiveWeapon == i ? -1 : i;
			}
		}

		// Смена: сначала убрать текущее, потом достать нужное
		var current = CurrentWeapon;
		if ( ActiveWeapon != wantedWeapon )
		{
			if ( current is not null && current.IsOut )
			{
				current.BeginHolster();
			}
			else
			{
				ActiveWeapon = wantedWeapon;
				shownWeapon = wantedWeapon;
				CurrentWeapon?.Equip( local: true );
			}
		}
		else if ( current is not null && !current.IsOut && !current.IsHolstering )
		{
			// Вернулись к жизни / руки освободились: достаём снова
			shownWeapon = ActiveWeapon;
			current.Equip( local: true );
		}

		UpdateCurrentWeapon( dt );
	}

	void UpdateCurrentWeapon( float dt )
	{
		var w = CurrentWeapon;
		if ( w is null || !w.IsOut )
		{
			WeaponAiming = false;
			return;
		}

		bool input = !LockInput;
		var inp = new Weapon.OwnerInput
		{
			AttackPressed = input && Input.Pressed( "Attack1" ),
			AttackDown = input && Input.Down( "Attack1" ),
			AimDown = input && Input.Down( "Attack2" ),
			ReloadPressed = input && Input.Pressed( "Reload" ),
			FireModePressed = input && fireModeActionOk && Input.Pressed( FireModeAction ),
			MustLower = !CanUseWeapon || BlockWeapon,
			CancelReload = (isRunning || isFastRunning) && !AllowSprintReload
		};

		w.OwnerUpdate( dt, inp );
		WeaponAiming = w.IsAiming;
	}

	/// <summary>После камеры: поставить модель от первого лица.</summary>
	/// <summary>Ближняя плоскость камеры при оружии в руках: вьюмодель ближе 16 юнитов и иначе обрезается.</summary>
	[Property, Group( "Weapons" )] public float WeaponCameraZNear { get; set; } = 1f;

	float? sceneZNear;

	void PlaceWeaponViewModel( CameraComponent cam, float dt )
	{
		var w = CurrentWeapon;
		bool shown = w is not null && !IsProxy && w.IsOut;
		if ( shown )
		{
			sceneZNear ??= cam.ZNear;
			cam.ZNear = MathF.Min( sceneZNear.Value, WeaponCameraZNear );
		}
		else if ( sceneZNear.HasValue )
		{
			cam.ZNear = sceneZNear.Value;
			sceneZNear = null;
		}

		if ( w is null || IsProxy ) return;

		float lowered = BlockWeapon ? 1f : 1f - WeaponReadiness;
		w.PlaceViewModel( cam, dt, lowered );
	}

	/// <summary>Анимация тела с оружием (у всех).</summary>
	void UpdateWeaponBodyAnim()
	{
		if ( anim is null ) return;

		var w = (IsProxy ? (shownWeapon >= 0 && shownWeapon < weapons.Count ? weapons[shownWeapon] : null) : CurrentWeapon);
		bool holding = w is not null && w.IsOut && Life == LifeState.Alive && !HandsUp && !IsRestrained;

		anim.HoldType = holding ? w.Data.HoldType : CitizenAnimationHelper.HoldTypes.None;
		anim.IsWeaponLowered = holding && (IsRunning || IsFastRunning || IsClimbing);
	}

	// =====================================================================
	//  Отдача и попадания
	// =====================================================================
	/// <summary>Отдача двигает настоящий прицел: вверх и в сторону (градусы).</summary>
	public void ApplyAimRecoil( float up, float side )
	{
		if ( IsProxy ) return;
		var a = EyeAngles;
		EyeAngles = new Angles( MathX.Clamp( a.pitch - up, -89f, 89f ), a.yaw + side, 0f );
	}

	/// <summary>Луч выстрела попал (у стрелявшего). Стадия 2: отправка хосту, урон по хитбоксам.</summary>
	public void OnWeaponHitscan( Weapon weapon, SceneTraceResult tr )
	{
	}

	// =====================================================================
	//  Сетевые события
	// =====================================================================
	public void BroadcastWeaponFire( int index, Vector3 hitPos )
	{
		if ( IsProxy ) return;
		NetWeaponFire( index, hitPos );
	}

	[Rpc.Broadcast( NetFlags.Unreliable )]
	void NetWeaponFire( int index, Vector3 hitPos )
	{
		if ( !IsProxy ) return; // у себя эффекты уже сыграны
		if ( Rpc.Calling && Rpc.Caller is not null && GameObject.Network.Active && Rpc.Caller.Id != GameObject.Network.OwnerId ) return;
		if ( index < 0 || index >= weapons.Count ) return;

		weapons[index].PlayRemoteFire( hitPos );
#pragma warning disable CS0618 // тело цитизена на AnimGraph1: Set ещё работает
		Body?.Set( "b_attack", true );
#pragma warning restore CS0618
	}

	public void BroadcastWeaponReload( int index, bool empty )
	{
		if ( IsProxy ) return;
		NetWeaponReload( index, empty );
	}

	[Rpc.Broadcast]
	void NetWeaponReload( int index, bool empty )
	{
		if ( !IsProxy ) return;
		if ( Rpc.Calling && Rpc.Caller is not null && GameObject.Network.Active && Rpc.Caller.Id != GameObject.Network.OwnerId ) return;
		if ( index < 0 || index >= weapons.Count ) return;

#pragma warning disable CS0618
		Body?.Set( "b_reload", true );
#pragma warning restore CS0618

		// Звуки перезарядки у тела (по таймингу ресурса)
		var data = weapons[index].Data;
		var list = empty && data.ReloadEmptySounds.Count > 0 ? data.ReloadEmptySounds : data.ReloadSounds;
		_ = PlayTimedSoundsAt( list );
	}

	async System.Threading.Tasks.Task PlayTimedSoundsAt( List<TimedSound> list )
	{
		float t = 0f;
		foreach ( var s in list )
		{
			if ( s.Time > t ) await Task.DelaySeconds( s.Time - t );
			t = s.Time;
			if ( !IsValid || IsDead ) return;
			if ( s.Sound is not null ) Sound.Play( s.Sound, WorldPosition + Vector3.Up * 50f );
		}
	}
}
