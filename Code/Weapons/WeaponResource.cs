using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Citizen;

/// <summary>Режим огня.</summary>
[Flags]
public enum FireModes
{
	None = 0,
	Semi = 1,
	Burst = 2,
	Auto = 4
}

/// <summary>Слот в снаряжении.</summary>
public enum WeaponSlot
{
	Primary = 0,
	Secondary = 1
}

/// <summary>
/// Описание оружия (файл .weapon). Все характеристики и баланс правятся здесь, без кода.
///
/// Набор характеристик повторяет MW Base (Garry's Mod, ViperCZ / ArachnitCZ): урон вблизи/вдали с затуханием,
/// конус разброса от бедра / в прицеле / прирост за выстрел, отдача диапазонами со снижением в прицеле,
/// тактическая и пустая перезарядка, патрон в патроннике. Дистанции в метрах (1 м = 39.37 юнита).
/// Стадия 1 использует: магазин, темп, режимы, времена задач, разброс, отдачу, звуки и модели.
/// Урон, пробитие и множители попаданий используются со стадии 2.
/// </summary>
[AssetType( Name = "Weapon", Extension = "weapon", Category = "Quasar" )]
public sealed class WeaponResource : GameResource
{
	// ================= Общее =================
	[Property, Group( "Info" )] public string DisplayName { get; set; } = "ОРУЖИЕ";
	[Property, Group( "Info" )] public string ShortName { get; set; } = "WPN";
	[Property, Group( "Info" )] public WeaponSlot Slot { get; set; } = WeaponSlot.Primary;
	[Property, Group( "Info" )] public CitizenAnimationHelper.HoldTypes HoldType { get; set; } = CitizenAnimationHelper.HoldTypes.Rifle;

	// ================= Модели =================
	/// <summary>Модель от первого лица (с анимграфом: b_attack, b_reload, ironsights, b_deploy...).</summary>
	[Property, Group( "Models" )] public Model ViewModel { get; set; }

	/// <summary>Руки от первого лица (бонмерж на ViewModel).</summary>
	/// <summary>Граф анимаций вьюмодели (.ag, AnimGraph2). Без него модель стоит в бинд-позе.</summary>
	[Property, Group( "Models" )] public Sandbox.Animation.Graph ViewModelGraph { get; set; }

	[Property, Group( "Models" )] public Model ArmsModel { get; set; }
	[Property, Group( "Models" )] public ulong ViewModelBodyGroups { get; set; }
	[Property, Group( "Models" )] public ulong ArmsBodyGroups { get; set; } = 21;

	/// <summary>Модель в руке у тела (видят другие игроки, тень у своего).</summary>
	[Property, Group( "Models" )] public Model WorldModel { get; set; }

	/// <summary>FOV (по горизонтали при 16:9), под который сделана модель от первого лица.</summary>
	[Property, Group( "Models" ), Range( 60f, 120f )] public float ViewModelFov { get; set; } = 90f;

	/// <summary>Сдвиг модели от первого лица (вперёд, влево, вверх).</summary>
	[Property, Group( "Models" )] public Vector3 ViewModelOffset { get; set; }

	// ================= Магазин =================
	[Property, Group( "Ammo" ), Range( 1, 200 )] public int ClipSize { get; set; } = 30;

	/// <summary>Патрон в патроннике: тактическая перезарядка даёт ClipSize + 1.</summary>
	[Property, Group( "Ammo" )] public bool HasChamber { get; set; } = true;

	/// <summary>Запас патронов при выдаче (сверх магазина).</summary>
	[Property, Group( "Ammo" ), Range( 0, 1000 )] public int StartReserve { get; set; } = 120;

	/// <summary>Тип патрона (общий запас у одинаковых, со стадии с инвентарём).</summary>
	[Property, Group( "Ammo" )] public string AmmoType { get; set; } = "556";

	// ================= Огонь =================
	[Property, Group( "Fire" ), Range( 30, 1500 )] public float Rpm { get; set; } = 800f;
	[Property, Group( "Fire" )] public FireModes FireModes { get; set; } = FireModes.Auto | FireModes.Semi;
	[Property, Group( "Fire" ), Range( 2, 5 )] public int BurstRounds { get; set; } = 3;

	/// <summary>Темп внутри очереди (0 = как Rpm).</summary>
	[Property, Group( "Fire" ), Range( 0, 1500 )] public float BurstRpm { get; set; } = 0f;

	/// <summary>Задержка спуска перед первым выстрелом, сек (MW: Trigger.Time).</summary>
	[Property, Group( "Fire" ), Range( 0f, 1f )] public float TriggerDelay { get; set; } = 0f;

	/// <summary>Передёргивание затвора после каждого выстрела (болтовка, помпа), сек. 0 = нет.</summary>
	[Property, Group( "Fire" ), Range( 0f, 3f )] public float RechamberTime { get; set; } = 0f;

	// ================= Пуля (стадия 2) =================
	[Property, Group( "Bullet" ), Range( 1, 200 )] public float DamageClose { get; set; } = 30f;
	[Property, Group( "Bullet" ), Range( 1, 200 )] public float DamageFar { get; set; } = 22f;

	/// <summary>С какой дистанции начинается спад урона, м.</summary>
	[Property, Group( "Bullet" ), Range( 0, 300 )] public float DropOffStart { get; set; } = 25f;

	/// <summary>За сколько метров после DropOffStart урон доходит до DamageFar.</summary>
	[Property, Group( "Bullet" ), Range( 1, 300 )] public float EffectiveRange { get; set; } = 40f;

	/// <summary>Максимальная дальность луча, м.</summary>
	[Property, Group( "Bullet" ), Range( 10, 2000 )] public float Range { get; set; } = 500f;

	[Property, Group( "Bullet" ), Range( 1f, 4f )] public float HeadshotMultiplier { get; set; } = 1.4f;
	[Property, Group( "Bullet" ), Range( 0.3f, 1f )] public float LimbMultiplier { get; set; } = 0.9f;
	[Property, Group( "Bullet" ), Range( 1, 20 )] public int Pellets { get; set; } = 1;

	[Property, Group( "Bullet" ), Range( 0, 5 )] public int PenetrationCount { get; set; } = 1;
	[Property, Group( "Bullet" ), Range( 0f, 1f )] public float PenetrationDamageScale { get; set; } = 0.6f;

	// ================= Разброс (конус, градусы) =================
	[Property, Group( "Cone" ), Range( 0f, 15f )] public float ConeHip { get; set; } = 3.5f;
	[Property, Group( "Cone" ), Range( 0f, 5f )] public float ConeAds { get; set; } = 0.15f;

	/// <summary>Прирост конуса за выстрел.</summary>
	[Property, Group( "Cone" ), Range( 0f, 5f )] public float ConeIncrease { get; set; } = 0.35f;
	[Property, Group( "Cone" ), Range( 0f, 20f )] public float ConeMax { get; set; } = 6f;

	/// <summary>Скорость возврата конуса, градусов в секунду.</summary>
	[Property, Group( "Cone" ), Range( 0f, 60f )] public float ConeRecovery { get; set; } = 12f;

	// ================= Отдача (градусы за выстрел) =================
	[Property, Group( "Recoil" )] public Vector2 RecoilVertical { get; set; } = new( 0.55f, 0.8f );
	[Property, Group( "Recoil" )] public Vector2 RecoilHorizontal { get; set; } = new( -0.25f, 0.3f );

	/// <summary>Множитель отдачи в прицеле.</summary>
	[Property, Group( "Recoil" ), Range( 0f, 1.5f )] public float RecoilAdsScale { get; set; } = 0.7f;

	/// <summary>Насколько отдача растёт с каждым выстрелом очереди (MW: SprayRounds * 0.1).</summary>
	[Property, Group( "Recoil" ), Range( 0f, 0.5f )] public float RecoilSprayGrowth { get; set; } = 0.06f;

	/// <summary>Предел роста отдачи в очереди, выстрелов.</summary>
	[Property, Group( "Recoil" ), Range( 1, 40 )] public int RecoilSprayCap { get; set; } = 10;

	/// <summary>Визуальный толчок камеры (не влияет на точку попадания).</summary>
	[Property, Group( "Recoil" ), Range( 0f, 20f )] public float VisualKick { get; set; } = 3f;

	// ================= Времена задач, сек =================
	[Property, Group( "Timing" ), Range( 0.05f, 3f )] public float DeployTime { get; set; } = 0.55f;
	[Property, Group( "Timing" ), Range( 0.05f, 3f )] public float HolsterTime { get; set; } = 0.4f;
	[Property, Group( "Timing" ), Range( 0.3f, 8f )] public float ReloadTime { get; set; } = 2.2f;
	[Property, Group( "Timing" ), Range( 0.3f, 8f )] public float ReloadEmptyTime { get; set; } = 2.8f;

	/// <summary>Доля перезарядки, после которой новый магазин уже вставлен (отмена после неё патроны не теряет).</summary>
	[Property, Group( "Timing" ), Range( 0.1f, 1f )] public float ReloadCommitFraction { get; set; } = 0.7f;

	/// <summary>Время выхода в прицел.</summary>
	[Property, Group( "Timing" ), Range( 0.05f, 1.5f )] public float AdsTime { get; set; } = 0.25f;
	[Property, Group( "Timing" ), Range( 0.05f, 1.5f )] public float FireModeSwitchTime { get; set; } = 0.3f;

	// ================= Прицел =================
	/// <summary>FOV камеры в прицеле как доля от обычного.</summary>
	[Property, Group( "Aim" ), Range( 0.2f, 1f )] public float AdsFovScale { get; set; } = 0.8f;

	/// <summary>Скорость ходьбы в прицеле как доля.</summary>
	[Property, Group( "Aim" ), Range( 0.2f, 1f )] public float AdsMoveScale { get; set; } = 0.65f;

	/// <summary>Скорость ходьбы с этим оружием в руках как доля (тяжесть).</summary>
	[Property, Group( "Aim" ), Range( 0.5f, 1.1f )] public float MoveScale { get; set; } = 0.95f;

	// ================= Звуки =================
	[Property, Group( "Sounds" )] public SoundEvent FireSound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent DryFireSound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent DeploySound { get; set; }
	[Property, Group( "Sounds" )] public SoundEvent FireModeSound { get; set; }

	/// <summary>Звуки перезарядки по времени (секунды от начала). Для пустой — свой список, иначе этот.</summary>
	[Property, Group( "Sounds" )] public List<TimedSound> ReloadSounds { get; set; } = new();
	[Property, Group( "Sounds" )] public List<TimedSound> ReloadEmptySounds { get; set; } = new();

	public float FireInterval => 60f / MathF.Max( Rpm, 1f );
	public float BurstInterval => 60f / MathF.Max( BurstRpm > 0f ? BurstRpm : Rpm, 1f );
	public int MaxLoaded => ClipSize + (HasChamber ? 1 : 0);

}

/// <summary>Звук в определённый момент анимации.</summary>
public struct TimedSound
{
	[KeyProperty] public float Time { get; set; }
	[KeyProperty] public SoundEvent Sound { get; set; }
}
