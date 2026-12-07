#pragma warning disable CS0618 // CitizenAnimationHelper / Body.Set используют AnimGraph1: работают, но помечены obsolete

using System;
using System.Linq;
using Sandbox;
using Sandbox.Citizen;

/// <summary>Положение тела игрока. Порядок важен: чем больше значение, тем ниже игрок.</summary>
public enum PlayerStance
{
	Stand = 0,
	Crouch = 1,
	Prone = 2
}

/// <summary>
/// FPS-контроллер v8 (тактическое передвижение).
///
/// Файлы класса (partial):
///  - FpsPlayer.cs          настройки, состояние, главный цикл (этот файл)
///  - FpsPlayer.Stance.cs   стойки (стоя / присед / лёжа), слайд, рыбка (dolphin dive), тактический спринт
///  - FpsPlayer.Climb.cs    вольт и перелазка
///  - FpsPlayer.Camera.cs   голова живого человека: походка, инерция, пружины, наклоны Q/E
///  - FpsPlayer.Vitals.cs   здоровье, выносливость, урон
///  - FpsPlayer.Body.cs     модель, анимация, шаги, сетевое состояние для других игроков
///
/// Управление по умолчанию (MW-стиль):
///  Ctrl  тап: присед / встать; удержание: лечь. На бегу: слайд. В слайде: отмена слайда.
///  Z     лечь / встать. На бегу: рыбка (бросок вперёд в положение лёжа).
///  Space прыжок; лёжа: подняться в присед; в приседе: встать (настраивается).
///  Shift бег; двойной Shift: тактический спринт (ограничен по времени).
///  Alt   тихий шаг.  Q/E наклоны.
/// </summary>
[Title( "FPS Player" ), Category( "Quasar" ), Icon( "directions_run" )]
public sealed partial class FpsPlayer : Component
{
	// ================= Скорости (единицы S&box = дюймы) =================
	[Property, Group( "Speed" )] public float WalkSpeed { get; set; } = 120f;
	[Property, Group( "Speed" )] public float RunSpeed { get; set; } = 230f;
	[Property, Group( "Speed" )] public float FastRunSpeed { get; set; } = 330f;

	/// <summary>Тихий шаг (Alt): медленно и почти бесшумно.</summary>
	[Property, Group( "Speed" )] public float SlowWalkSpeed { get; set; } = 68f;

	/// <summary>Множитель скорости при движении назад (MW: пятиться медленнее).</summary>
	[Property, Group( "Speed" ), Range( 0.4f, 1f )] public float BackwardSpeedScale { get; set; } = 0.75f;

	/// <summary>Множитель скорости при чистом стрейфе.</summary>
	[Property, Group( "Speed" ), Range( 0.5f, 1f )] public float StrafeSpeedScale { get; set; } = 0.9f;

	[Property, Group( "Speed" ), Range( 0.1f, 0.6f )] public float DoubleTapWindow { get; set; } = 0.3f;
	[Property, Group( "Speed" )] public bool ForwardOnlySprint { get; set; } = true;

	// ================= Тактический спринт =================
	/// <summary>Сколько секунд длится тактический спринт на полном запасе. 0 = без ограничения.</summary>
	[Property, Group( "Tactical Sprint" )] public float TacticalSprintDuration { get; set; } = 4.5f;

	/// <summary>За сколько секунд запас восстанавливается с нуля до полного.</summary>
	[Property, Group( "Tactical Sprint" )] public float TacticalSprintRechargeTime { get; set; } = 4f;

	/// <summary>Пауза перед восстановлением (восстанавливается только когда игрок не бежит).</summary>
	[Property, Group( "Tactical Sprint" )] public float TacticalSprintRechargeDelay { get; set; } = 0.75f;

	// ================= Движение =================
	[Property, Group( "Movement" )] public float JumpPower { get; set; } = 270f;
	[Property, Group( "Movement" ), Range( 0.5f, 2f )] public float GravityScale { get; set; } = 1.3f;
	[Property, Group( "Movement" )] public float Acceleration { get; set; } = 9f;
	[Property, Group( "Movement" )] public float GroundFriction { get; set; } = 5f;
	[Property, Group( "Movement" )] public float AirFriction { get; set; } = 0.1f;
	[Property, Group( "Movement" )] public float AirControlSpeed { get; set; } = 60f;
	[Property, Group( "Movement" )] public float JumpBuffer { get; set; } = 0.12f;

	/// <summary>Множитель скорости при полном наклоне Q/E.</summary>
	[Property, Group( "Movement" ), Range( 0.3f, 1f )] public float LeanMoveSpeedScale { get; set; } = 0.75f;

	/// <summary>Множитель скорости при истощении (стамина на нуле).</summary>
	[Property, Group( "Movement" ), Range( 0.3f, 1f )] public float ExhaustedSpeedScale { get; set; } = 0.85f;

	/// <summary>С какой скорости падения после приземления игрок ненадолго замедляется.</summary>
	[Property, Group( "Movement" )] public float HardLandingSpeed { get; set; } = 330f;

	// ================= Ввод (действия из Project Settings → Input) =================
	[Property, Group( "Input" )] public string LeanLeftAction { get; set; } = "LeanLeft";
	[Property, Group( "Input" )] public string LeanRightAction { get; set; } = "LeanRight";

	/// <summary>Лечь / встать; на бегу: рыбка. Создай действие с таким именем (клавиша Z).</summary>
	[Property, Group( "Input" )] public string ProneAction { get; set; } = "Prone";

	/// <summary>Тихий шаг. По умолчанию стандартное действие Walk (Alt).</summary>
	[Property, Group( "Input" )] public string SlowWalkAction { get; set; } = "Walk";

	/// <summary>Наклоны переключаются нажатием, а не удержанием.</summary>
	[Property, Group( "Input" )] public bool ToggleLean { get; set; } = false;

	// ================= Приседание =================
	[Property, Group( "Crouch" )] public float CrouchSpeed { get; set; } = 75f;
	[Property, Group( "Crouch" )] public float StandHeight { get; set; } = 64f;
	[Property, Group( "Crouch" )] public float CrouchHeight { get; set; } = 36f;
	[Property, Group( "Crouch" )] public float CrouchEyeHeight { get; set; } = 34f;

	/// <summary>true: присед нажатием (MW). false: присед, пока клавиша зажата.</summary>
	[Property, Group( "Crouch" )] public bool ToggleCrouch { get; set; } = true;
	[Property, Group( "Crouch" ), Range( 0.04f, 0.25f )] public float CrouchSmoothTime { get; set; } = 0.09f;

	/// <summary>Удержание приседа дольше этого времени кладёт игрока (только в режиме ToggleCrouch). 0 = выкл.</summary>
	[Property, Group( "Crouch" ), Range( 0f, 1f )] public float CrouchHoldToProneTime { get; set; } = 0.4f;

	/// <summary>Прыжок из приседа сначала поднимает игрока (MW). Выкл: прыжок прямо из приседа.</summary>
	[Property, Group( "Crouch" )] public bool JumpStandsUp { get; set; } = true;

	// ================= Положение лёжа =================
	[Property, Group( "Prone" )] public bool EnableProne { get; set; } = true;
	[Property, Group( "Prone" )] public float ProneHeight { get; set; } = 20f;
	[Property, Group( "Prone" )] public float ProneEyeHeight { get; set; } = 13f;
	[Property, Group( "Prone" )] public float ProneSpeed { get; set; } = 40f;

	/// <summary>Сколько секунд занимает лечь. Всё это время нельзя бежать, прыгать и стрелять.</summary>
	[Property, Group( "Prone" ), Range( 0.1f, 1.5f )] public float ProneDownTime { get; set; } = 0.55f;

	/// <summary>Сколько секунд занимает встать из положения лёжа.</summary>
	[Property, Group( "Prone" ), Range( 0.1f, 1.5f )] public float ProneUpTime { get; set; } = 0.65f;

	/// <summary>Насколько высоко можно поднять взгляд лёжа, градусы.</summary>
	[Property, Group( "Prone" ), Range( 20f, 89f )] public float ProneMaxLookUp { get; set; } = 55f;

	/// <summary>Боковое смещение головы при наклоне лёжа.</summary>
	[Property, Group( "Prone" )] public float ProneLeanDistance { get; set; } = 7f;

	/// <summary>Предел скорости поворота лёжа, град/с (вес тела на локтях). 0 = без ограничения.</summary>
	[Property, Group( "Prone" )] public float ProneMaxTurnRate { get; set; } = 0f;

	// ================= Рыбка (dolphin dive) =================
	[Property, Group( "Dive" )] public bool EnableDive { get; set; } = true;
	[Property, Group( "Dive" )] public float DiveMinSpeed { get; set; } = 200f;
	[Property, Group( "Dive" )] public float DiveForwardSpeed { get; set; } = 340f;
	[Property, Group( "Dive" )] public float DiveUpSpeed { get; set; } = 175f;

	/// <summary>Сколько скорости остаётся при касании земли (дальше тормозит трение).</summary>
	[Property, Group( "Dive" ), Range( 0f, 1f )] public float DiveLandKeepSpeed { get; set; } = 0.45f;

	/// <summary>Время на восстановление после приземления рыбкой (вместо обычного «лечь»).</summary>
	[Property, Group( "Dive" ), Range( 0.1f, 1f )] public float DiveLandRecovery { get; set; } = 0.35f;

	// ================= Слайд (бег + присед) =================
	[Property, Group( "Slide" )] public bool EnableSlide { get; set; } = true;
	[Property, Group( "Slide" )] public float SlideMinSpeed { get; set; } = 200f;
	[Property, Group( "Slide" )] public float SlideDuration { get; set; } = 0.9f;
	[Property, Group( "Slide" ), Range( 1f, 1.4f )] public float SlideBoost { get; set; } = 1.1f;
	[Property, Group( "Slide" ), Range( 0f, 4f )] public float SlideSteer { get; set; } = 1.2f;
	[Property, Group( "Slide" )] public float SlideCooldown { get; set; } = 0.8f;

	/// <summary>Повторное нажатие приседа в слайде (или отпускание в режиме удержания) отменяет слайд и поднимает игрока.</summary>
	[Property, Group( "Slide" )] public bool SlideCancelByCrouch { get; set; } = true;

	// ================= Наклоны Q/E =================
	[Property, Group( "Lean" )] public bool EnableLean { get; set; } = true;
	[Property, Group( "Lean" )] public float LeanDistance { get; set; } = 16f;
	[Property, Group( "Lean" ), Range( -15f, 15f )] public float LeanRoll { get; set; } = 8f;
	[Property, Group( "Lean" ), Range( 0.03f, 0.3f )] public float LeanSmoothTime { get; set; } = 0.1f;

	// ================= Вольтинг и перелазка =================
	[Property, Group( "Climbing" )] public bool EnableClimbing { get; set; } = true;
	[Property, Group( "Climbing" )] public float MinObstacleHeight { get; set; } = 20f;
	[Property, Group( "Climbing" )] public float VaultMaxHeight { get; set; } = 46f;
	[Property, Group( "Climbing" )] public float MantleMaxHeight { get; set; } = 80f;
	[Property, Group( "Climbing" )] public float ReachDistance { get; set; } = 28f;
	[Property, Group( "Climbing" )] public float VaultMaxDepth { get; set; } = 56f;
	[Property, Group( "Climbing" )] public float VaultDuration { get; set; } = 0.7f;
	[Property, Group( "Climbing" )] public float MantleDuration { get; set; } = 1.4f;
	[Property, Group( "Climbing" )] public float ApproachDistance { get; set; } = 70f;
	[Property, Group( "Climbing" )] public float ClimbIntentWindow { get; set; } = 0.5f;
	[Property, Group( "Climbing" )] public float ClimbCooldown { get; set; } = 0.3f;
	[Property, Group( "Climbing" )] public float VaultClearance { get; set; } = 6f;
	[Property, Group( "Climbing" ), Range( 0f, 2f )] public float ClimbCameraIntensity { get; set; } = 1f;
	[Property, Group( "Climbing" )] public bool DebugClimb { get; set; } = false;

	// ================= Переступание мелких препятствий =================
	[Property, Group( "Stepping" )] public bool EnableAutoStep { get; set; } = true;
	[Property, Group( "Stepping" )] public float AutoStepMaxHeight { get; set; } = 19f;
	[Property, Group( "Stepping" ), Range( 0.04f, 0.25f )] public float StepSmoothTime { get; set; } = 0.14f;
	[Property, Group( "Stepping" ), Range( 0f, 1.5f )] public float StepFeelIntensity { get; set; } = 0.5f;

	// ================= Готовность оружия (для будущей системы стрельбы) =================
	/// <summary>Сколько секунд после обычного бега оружие поднимается в боевое положение.</summary>
	[Property, Group( "Weapon Readiness" )] public float SprintOutTime { get; set; } = 0.2f;

	/// <summary>То же после тактического спринта (оружие поднято выше / в сторону, дольше возвращать).</summary>
	[Property, Group( "Weapon Readiness" )] public float FastSprintOutTime { get; set; } = 0.35f;

	// ================= Камера: общее =================
	[Property, Group( "Camera" )] public float EyeHeight { get; set; } = 60f;
	[Property, Group( "Camera" )] public float BaseFov { get; set; } = 80f;
	[Property, Group( "Camera" )] public float RunFovBoost { get; set; } = 4f;
	[Property, Group( "Camera" )] public float FastRunFovBoost { get; set; } = 7f;
	[Property, Group( "Camera" )] public bool CameraCollision { get; set; } = true;
	[Property, Group( "Camera" )] public float CameraCollisionRadius { get; set; } = 4f;

	// ================= Голова: ощущение =================
	[Property, Group( "Head Feel" ), Range( 0f, 0.12f )] public float LookSmoothTime { get; set; } = 0.045f;
	[Property, Group( "Head Feel" ), Range( 0.005f, 0.12f )] public float HeadSmoothTime { get; set; } = 0.035f;
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float GaitIntensity { get; set; } = 1f;
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float StepImpact { get; set; } = 1f;
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float LandingImpact { get; set; } = 1f;
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float LandingPitchKick { get; set; } = 1f;
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float InertiaAmount { get; set; } = 1f;
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float SprintLean { get; set; } = 1f;
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float IdleLife { get; set; } = 1f;

	/// <summary>Сила ощущения смены стойки (вес тела при падении на землю, подъёме).</summary>
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float StanceFeel { get; set; } = 1f;
	[Property, Group( "Head Feel" ), Range( -3f, 3f )] public float StrafeRoll { get; set; } = 1f;
	[Property, Group( "Head Feel" ), Range( -3f, 3f )] public float TurnBank { get; set; } = 1f;

	// ================= Модель игрока =================
	[Property, Group( "Body" )] public Model BodyModel { get; set; }
	[Property, Group( "Body" )] public bool UseCitizenAnimation { get; set; } = true;

	/// <summary>Скрыть своё тело от своей камеры (тень остаётся). Другие игроки тело видят всегда.</summary>
	[Property, Group( "Body" )] public bool HideBodyFromCamera { get; set; } = true;

	// ================= Звуки (необязательно) =================
	[Property, Group( "Sound" )] public SoundEvent FootstepSound { get; set; }
	[Property, Group( "Sound" )] public bool SurfaceFootsteps { get; set; } = true;

	/// <summary>Общая громкость шагов (свои и чужие).</summary>
	[Property, Group( "Sound" ), Range( 0f, 2f )] public float FootstepVolume { get; set; } = 1f;
	[Property, Group( "Sound" )] public SoundEvent JumpSound { get; set; }
	[Property, Group( "Sound" )] public SoundEvent LandSound { get; set; }
	[Property, Group( "Sound" )] public SoundEvent SlideSound { get; set; }

	/// <summary>Шорох снаряжения при смене стойки и рыбке. Пусто = звук поверхности.</summary>
	[Property, Group( "Sound" )] public SoundEvent StanceSound { get; set; }

	// ================= Здоровье и урон от падения =================
	[Property, Group( "Vitals" )] public float MaxHealth { get; set; } = 100f;
	[Property, Group( "Vitals" )] public float FallDamageMinSpeed { get; set; } = 420f;
	[Property, Group( "Vitals" )] public float FallDamageFatalSpeed { get; set; } = 850f;
	[Property, Group( "Vitals" )] public SoundEvent DamageSound { get; set; }

	// ================= Выносливость =================
	[Property, Group( "Stamina" )] public float MaxStamina { get; set; } = 100f;
	[Property, Group( "Stamina" )] public float RunStaminaDrain { get; set; } = 9f;
	[Property, Group( "Stamina" )] public float FastRunStaminaDrain { get; set; } = 22f;
	[Property, Group( "Stamina" )] public float JumpStaminaCost { get; set; } = 12f;
	[Property, Group( "Stamina" )] public float SlideStaminaCost { get; set; } = 16f;
	[Property, Group( "Stamina" )] public float DiveStaminaCost { get; set; } = 20f;
	[Property, Group( "Stamina" )] public float VaultStaminaCost { get; set; } = 14f;
	[Property, Group( "Stamina" )] public float MantleStaminaCost { get; set; } = 24f;
	[Property, Group( "Stamina" )] public float StaminaRegenIdle { get; set; } = 22f;
	[Property, Group( "Stamina" )] public float StaminaRegenWalk { get; set; } = 11f;
	[Property, Group( "Stamina" )] public float StaminaRegenDelay { get; set; } = 1.1f;
	[Property, Group( "Stamina" )] public float ExhaustionThreshold { get; set; } = 20f;

	// =====================================================================
	//  Публичное состояние (для HUD, оружия, взаимодействий и других систем)
	// =====================================================================

	/// <summary>"Честный" угол взгляда (без визуального сглаживания и тряски). Синхронизируется.</summary>
	[Sync] public Angles EyeAngles { get; set; }

	/// <summary>Текущая стойка. Синхронизируется: другие игроки видят, что ты лёг.</summary>
	[Sync] public PlayerStance Stance { get; private set; }

	public bool IsCrouching => Stance == PlayerStance.Crouch;
	public bool IsProne => Stance == PlayerStance.Prone;

	public bool IsRunning => IsProxy ? NetHas( NetMove.Running ) : isRunning;
	public bool IsFastRunning => IsProxy ? NetHas( NetMove.FastRunning ) : isFastRunning;
	public bool IsSliding => IsProxy ? NetHas( NetMove.Sliding ) : isSliding;
	public bool IsDiving => IsProxy ? NetHas( NetMove.Diving ) : isDiving;
	public bool IsClimbing => IsProxy ? NetHas( NetMove.Climbing ) : climb != ClimbState.None;
	public bool IsSlowWalking => IsProxy ? NetHas( NetMove.SlowWalk ) : isSlowWalking;

	/// <summary>Идёт переход в положение лёжа или из него (нельзя бежать, прыгать, стрелять).</summary>
	public bool IsStanceBusy => stanceBusyUntil > 0f;

	/// <summary>Текущий наклон: -1 влево ... +1 вправо. Синхронизируется (для хитбоксов и анимаций).</summary>
	public float LeanAmount => IsProxy ? NetLean : sideLean;

	/// <summary>Запас тактического спринта 0..1.</summary>
	public float TacticalSprintFuel => tacFuel;

	/// <summary>
	/// Готовность оружия 0..1. 0: бег, тактический спринт, вольт, рыбка, переход в лёжку.
	/// Растёт до 1 за SprintOutTime / FastSprintOutTime. Будущее оружие стреляет только при 1.
	/// </summary>
	public float WeaponReadiness { get; private set; } = 1f;
	public bool CanUseWeapon => WeaponReadiness >= 0.999f && !IsDead && !HandsUp && !IsRestrained;

	/// <summary>Скорость, которую видят все (у других игроков считается по движению модели).</summary>
	public Vector3 Velocity => IsProxy ? proxyVel : (cc?.Velocity ?? Vector3.Zero);

	/// <summary>Заблокировать ввод движения/прыжка/наклонов (например, пока открыт чат).</summary>
	public bool LockInput { get; set; }

	/// <summary>Заблокировать поворот мыши (например, когда вращаешь предмет в руках).</summary>
	public bool LockLook { get; set; }

	public SkinnedModelRenderer Body { get; private set; }

	/// <summary>Множитель скорости ходьбы (например, от тяжести переносимого предмета).</summary>
	public float MoveSpeedMultiplier { get; set; } = 1f;

	/// <summary>Множитель силы прыжка.</summary>
	public float JumpMultiplier { get; set; } = 1f;

	/// <summary>Запретить бег (например, при переноске тяжёлого).</summary>
	public bool BlockSprint { get; set; }

	/// <summary>Физический импульс камеры от действия (подбор, бросок, урон, отдача).</summary>
	public void AddCameraPunch( float pitchKick, float rollKick = 0f, float dropKick = 0f )
	{
		pitchVelocity += pitchKick;
		landVelocity += dropKick;
		roll += rollKick;
	}

	/// <summary>
	/// Стабильный луч прицеливания по "честному" взгляду (EyeAngles): не дрожит от походки и пружин.
	/// У своего игрока начало луча в камере (учитывает наклон Q/E), у чужого в расчётной точке глаз.
	/// </summary>
	public Ray AimRay => new Ray( EyePosition, EyeAngles.Forward );

	/// <summary>Точка глаз. Для своего игрока: позиция камеры. Для чужого: по стойке и наклону.</summary>
	public Vector3 EyePosition
	{
		get
		{
			if ( !IsProxy && Scene.Camera is not null )
				return Scene.Camera.WorldPosition;

			var right = Rotation.FromYaw( EyeAngles.yaw ).Right;
			float leanDist = Stance == PlayerStance.Prone ? ProneLeanDistance : LeanDistance;
			return WorldPosition + Vector3.Up * EyeHeightFor( Stance ) + right * (LeanAmount * leanDist);
		}
	}

	public Rotation AimRotation => EyeAngles.ToRotation();

	// =====================================================================
	//  Внутреннее состояние
	// =====================================================================
	CharacterController cc;

	Vector3 wishVelocity;
	Vector3 smoothVel;

	bool fastRunLatched;
	bool isRunning;
	bool isFastRunning;
	bool isSlowWalking;
	bool wasOnGround;

	TimeSince sinceShiftPress = 999f;
	TimeSince sinceJumpPressed = 999f;
	TimeSince sinceJumpStart = 999f;
	TimeSince sinceClimbEnd = 999f;
	TimeSince sinceSprint = 999f;
	bool jumpExtendPending;

	bool leanActionsOk;
	bool proneActionOk;
	bool slowWalkActionOk;

	float fallSpeed;

	// ---------------------------------------------------------------
	// Старт
	// ---------------------------------------------------------------
	protected override void OnStart()
	{
		cc = Components.Get<CharacterController>();
		if ( cc is null )
			Log.Warning( "[FpsPlayer] На объекте нет CharacterController: движение отключено." );

		EyeAngles = WorldRotation.Angles().WithPitch( 0 ).WithRoll( 0 );
		fov = BaseFov;

		CreateBody();
		SetupLife();
		currentEyeHeight = EyeHeight;
		eyeSmoothTime = CrouchSmoothTime;
		smoothZ = WorldPosition.z;
		proxyLastPos = WorldPosition;

		// Остальное (HUD, здоровье, экран смерти) настраивается в UpdateLocalPlayer(), когда
		// известно, чей это игрок. Здесь это ещё неизвестно: хост клонирует префаб и только потом
		// отдаёт его подключившемуся (NetworkSpawn), и в этот момент объект ещё "свой" для хоста.
		UpdateLocalPlayer();
	}

	bool localReady;
	bool panelsShown = true;

	/// <summary>
	/// Каждый кадр: HUD рисуется только у владельца, локальная инициализация выполняется один раз,
	/// когда объект точно наш (офлайн или уже заспавнен в сети и не прокси).
	/// </summary>
	void UpdateLocalPlayer()
	{
		bool mine = !IsProxy && (!Networking.IsActive || GameObject.Network.Active);

		// HUD, чат и подсказки чужого игрока не должны рисоваться на твоём экране.
		// Выключаем только экранные панели: сами компоненты (например, RpChat) должны
		// продолжать принимать Rpc, иначе чат от этого игрока не дойдёт.
		if ( panelsShown != mine )
		{
			panelsShown = mine;
			foreach ( var panel in Components.GetAll<ScreenPanel>( FindMode.EverythingInSelfAndDescendants ) )
				panel.Enabled = mine;
		}

		if ( mine && !localReady )
		{
			localReady = true;
			InitLocalPlayer();
		}
	}

	void InitLocalPlayer()
	{
		ResetSpawnSafety();
		InitCharacterName();
		Health = MaxHealth;
		Stamina = MaxStamina;
		Stance = PlayerStance.Stand;
		Life = LifeState.Alive;
		EnsureLifeOverlay();
		InitRestraintInput();
		InitWeaponInput();
		EnsureWeaponHud();

		// Проверяем, что действия существуют (иначе клавиши молча не работали бы)
		leanActionsOk = ActionExists( LeanLeftAction ) && ActionExists( LeanRightAction );
		proneActionOk = ActionExists( ProneAction );
		slowWalkActionOk = ActionExists( SlowWalkAction );

		if ( EnableLean && !leanActionsOk )
			Log.Warning( "[FpsPlayer] Нет действий '" + LeanLeftAction + "' / '" + LeanRightAction + "' в Project Settings → Input. Наклоны Q/E отключены." );
		if ( EnableProne && !proneActionOk )
			Log.Warning( "[FpsPlayer] Нет действия '" + ProneAction + "' в Project Settings → Input. Лечь можно только удержанием приседа, рыбка отключена." );
	}

	static bool ActionExists( string name )
	{
		if ( string.IsNullOrWhiteSpace( name ) ) return false;
		return Input.ActionNames.Any( a => string.Equals( a, name, StringComparison.OrdinalIgnoreCase ) );
	}

	// ---------------------------------------------------------------
	// Кадр: взгляд, ввод, вольтинг, камера, анимация
	// ---------------------------------------------------------------
	protected override void OnUpdate()
	{
		if ( cc is null ) return;

		UpdateBodyVisibility();
		UpdateRagdoll();
		UpdatePersonInteract();
		UpdateRestraintHost();
		UpdateWeaponsShared();
		UpdateLocalPlayer();

		if ( IsProxy )
		{
			UpdateProxy();
			return;
		}

		if ( !localReady ) return;

		float dt = Time.Delta;

		UpdateLife( dt );
		UpdateNotices();
		UpdateRestraintOwner( dt );
		UpdateWeaponsOwner( dt );

		if ( IsDead )
		{
			// Лежим: ни взгляда, ни движения; камера смерти и экран смерти
			leanInput = 0f;
			fastRunLatched = false;
			isSlowWalking = false;
			UpdateCamera();
			return;
		}

		UpdateLook( dt );

		if ( !LockInput )
		{
			ReadMovementInput();
			ReadStanceInput();
			ReadLeanInput();
		}
		else
		{
			leanInput = 0f;
			fastRunLatched = false;
			isSlowWalking = false;
		}

		if ( climb != ClimbState.None )
			UpdateClimb( dt );

		UpdateCamera();
		UpdateBodyAnimation( cc.Velocity, wishVelocity, cc.IsOnGround && climb == ClimbState.None );
	}

	void UpdateLook( float dt )
	{
		var look = LockLook ? Angles.Zero : Input.AnalogLook * WeaponLookScale;

		// Лёжа тело разворачивается на локтях: при желании ограничиваем скорость поворота
		if ( Stance == PlayerStance.Prone && ProneMaxTurnRate > 0f )
		{
			float maxYaw = ProneMaxTurnRate * dt;
			look = look.WithYaw( MathX.Clamp( look.yaw, -maxYaw, maxYaw ) );
		}

		float oldPitch = EyeAngles.pitch;

		var ang = EyeAngles + look;
		float pitch = MathX.Clamp( ang.pitch, -89f, 89f );

		// Лёжа высоко вверх не посмотреть: мягко дожимаем взгляд, а не дёргаем
		if ( Stance == PlayerStance.Prone && pitch < -ProneMaxLookUp )
			pitch = MathX.Lerp( pitch, -ProneMaxLookUp, MathF.Min( dt * 10f, 1f ) );

		EyeAngles = ang.WithPitch( pitch ).WithRoll( 0f );
		WorldRotation = Rotation.FromYaw( EyeAngles.yaw );

		yawRate = look.yaw / MathF.Max( dt, 0.001f );

		if ( LookSmoothTime > 0.001f )
		{
			lagYaw -= look.yaw;
			lagPitch -= EyeAngles.pitch - oldPitch;

			float k = 1f - MathF.Exp( -dt / LookSmoothTime );
			lagYaw -= lagYaw * k;
			lagPitch -= lagPitch * k;

			lagYaw = MathX.Clamp( lagYaw, -15f, 15f );
			lagPitch = MathX.Clamp( lagPitch, -15f, 15f );
		}
		else
		{
			lagYaw = 0f;
			lagPitch = 0f;
		}
	}

	void ReadMovementInput()
	{
		if ( Input.Pressed( "Jump" ) )
		{
			// Лёжа прыжок = подняться в присед (MW)
			if ( proneLatched || Stance == PlayerStance.Prone )
			{
				proneLatched = false;
				crouchLatched = true;
			}
			else
			{
				sinceJumpPressed = 0;
			}
		}

		if ( Input.Pressed( "Run" ) )
		{
			fastRunLatched = sinceShiftPress < DoubleTapWindow;
			sinceShiftPress = 0;
		}

		if ( !Input.Down( "Run" ) )
			fastRunLatched = false;

		isSlowWalking = slowWalkActionOk && Input.Down( SlowWalkAction );
	}

	// ---------------------------------------------------------------
	// Физика
	// ---------------------------------------------------------------
	protected override void OnFixedUpdate()
	{
		if ( IsProxy || cc is null || !localReady ) return;

		float dt = Time.Delta;

		if ( UpdateSpawnSafety() )
			return;

		if ( IsDead )
		{
			UpdateDeadPhysics( dt );
			return;
		}

		// Во время вольта/перелазки физику ведёт траектория (UpdateClimb)
		if ( climb != ClimbState.None )
		{
			UpdateReadiness( dt );
			PublishNetState();
			return;
		}

		cc.Acceleration = Acceleration * StanceAccelerationScale;
		UpdateStance();
		BuildWishVelocity( dt );
		ApplyEscortMovement();
		UpdateTacticalSprint( dt );
		UpdateStamina( dt );

		// Прыжок на препятствие = вольт или перелазка. Если препятствие впереди, но ещё далеко,
		// прыжок откладывается: подходим к нему, а не прыгаем сразу.
		bool climbIntent = EnableClimbing && !IsRestrained && sinceJumpPressed < ClimbIntentWindow && sinceClimbEnd > ClimbCooldown;
		var probe = climbIntent ? TryStartClimb() : ClimbProbe.None;

		if ( probe == ClimbProbe.Started )
		{
			sinceJumpPressed = 999f;
			climbPending = false;
			UpdateReadiness( dt );
			PublishNetState();
			return;
		}

		bool holdJump = climbIntent && probe == ClimbProbe.TooFar && cc.IsOnGround;
		if ( holdJump ) climbPending = true;
		if ( !cc.IsOnGround ) climbPending = false;

		TryStartSlide();
		if ( isSliding && !cc.IsOnGround ) EndSlide();

		var gravity = Scene.PhysicsWorld.Gravity * GravityScale;

		if ( cc.IsOnGround )
		{
			cc.Velocity = cc.Velocity.WithZ( 0 );

			if ( isSliding )
			{
				UpdateSlide( dt );
			}
			else
			{
				cc.Accelerate( wishVelocity );
				cc.ApplyFriction( GroundFriction, GroundStopSpeed );
			}

			bool wantsJump = !holdJump && (sinceJumpPressed < JumpBuffer || climbPending);

			// В приседе (режим нажатия) прыжок сначала поднимает игрока
			if ( wantsJump && JumpStandsUp && ToggleCrouch && crouchLatched && !isSliding )
			{
				crouchLatched = false;
				sinceJumpPressed = 999f;
				climbPending = false;
				wantsJump = false;
			}

			// Прыжок и рыбка стартуют с земли так же: импульс вверх, дальше полёт обычной физикой
			if ( wantsJump && CanJump )
				DoJump();
			else
				TryStartDive();
		}
		else
		{
			diveRequested = false;
			cc.Velocity += gravity * dt * 0.5f;

			// В рыбке управлять полётом почти нельзя
			float airControl = isDiving ? AirControlSpeed * 0.25f : AirControlSpeed;
			cc.Accelerate( wishVelocity.ClampLength( airControl ) );
			cc.ApplyFriction( AirFriction );
		}

		// Управляем встроенным переступанием CharacterController напрямую (лёжа порог ниже)
		float step = EnableAutoStep ? AutoStepMaxHeight : 0f;
		if ( Stance == PlayerStance.Prone ) step = MathF.Min( step, 8f );
		cc.StepHeight = step;
		cc.Move();

		// Слайд закончился ударом о стену
		if ( isSliding && cc.Velocity.WithZ( 0 ).Length < slideSpeed * 0.5f )
			EndSlide();

		if ( !cc.IsOnGround )
		{
			cc.Velocity += gravity * dt * 0.5f;
			fallSpeed = MathF.Max( fallSpeed, -cc.Velocity.z );
		}
		else
		{
			cc.Velocity = cc.Velocity.WithZ( 0 );
		}

		if ( !wasOnGround && cc.IsOnGround )
			OnLanded();

		if ( cc.IsOnGround )
			fallSpeed = 0f;

		wasOnGround = cc.IsOnGround;

		UpdateReadiness( dt );
		PublishNetState();
	}

	bool CanJump => !IsRestrained && !IsExhausted && !IsStanceBusy && Stance != PlayerStance.Prone && !isDiving && !IsDead;

	void DoJump()
	{
		if ( isSliding )
		{
			// Прыжок из слайда сохраняет инерцию и поднимает игрока (slide cancel)
			EndSlide();
			crouchLatched = false;
		}

		cc.Punch( Vector3.Up * JumpPower * JumpMultiplier );
		SpendStamina( JumpStaminaCost );
		sinceJumpPressed = 999f;
		climbPending = false;

		landVelocity = -45f * LandingImpact;
		sinceJumpStart = 0;
		jumpExtendPending = true;

		BroadcastMoveSound( (int)MoveSound.Jump, 1f );
	}

	void OnLanded()
	{
		bool fromDive = isDiving;
		if ( isDiving )
			EndDive();

		if ( fallSpeed > 80f || fromDive )
		{
			float impact = fromDive ? MathF.Max( fallSpeed, 260f ) : fallSpeed;

			landVelocity = -MathF.Min( impact * 0.45f, 200f ) * LandingImpact;
			pitchVelocity = MathF.Min( impact * 0.22f, 120f ) * LandingPitchKick;

			BroadcastMoveSound( (int)MoveSound.Land, MathX.Clamp( impact / 500f, 0.3f, 1.3f ) );

			// Тяжёлое приземление: лёгкий крен на случайную ногу и тряска
			float heavy = MathX.Clamp( (impact - 250f) / 400f, 0f, 1f );
			if ( heavy > 0f )
			{
				roll += (Random.Shared.Next( 0, 2 ) == 0 ? -1f : 1f) * 2.5f * heavy * CameraMotion;
				AddShake( 0.35f * heavy );
			}

			// Жёсткое приземление: на секунду тяжелее двигаться
			if ( fallSpeed > HardLandingSpeed )
			{
				float k = MathX.Clamp( (fallSpeed - HardLandingSpeed) / 300f, 0f, 1f );
				landingSlowAmount = MathX.Lerp( 0.25f, 0.6f, k );
				landingSlowUntil = MathX.Lerp( 0.35f, 0.9f, k );
			}

			if ( fallSpeed > FallDamageMinSpeed )
			{
				float frac = (fallSpeed - FallDamageMinSpeed) / MathF.Max( FallDamageFatalSpeed - FallDamageMinSpeed, 1f );
				TakeDamage( MathX.Clamp( frac, 0f, 1f ) * MaxHealth );
			}
		}
	}

	void UpdateReadiness( float dt )
	{
		bool proneTransition = IsStanceBusy && (Stance == PlayerStance.Prone || stanceFromProne);
		bool blocked = isRunning || isFastRunning || climb != ClimbState.None || isDiving || proneTransition || IsDead;

		if ( blocked )
		{
			if ( isRunning || isFastRunning )
				lastSprintWasFast = isFastRunning;

			WeaponReadiness = 0f;
			return;
		}

		float outTime = lastSprintWasFast ? FastSprintOutTime : SprintOutTime;
		WeaponReadiness = MathF.Min( 1f, WeaponReadiness + dt / MathF.Max( outTime, 0.01f ) );
	}

	bool lastSprintWasFast;

	// ===============================================================
	//  ТРЕЙСЫ
	// ===============================================================
	SceneTraceResult TraceRay( Vector3 from, Vector3 to )
	{
		return Scene.Trace.Ray( from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "carried", "player" )
			.Run();
	}

	SceneTraceResult TraceSphere( Vector3 from, Vector3 to, float radius )
	{
		return Scene.Trace.Sphere( radius, from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "carried" )
			.Run();
	}

	SceneTraceResult TraceBox( BBox box, Vector3 from, Vector3 to )
	{
		return Scene.Trace.Box( box, from, to )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "carried" )
			.Run();
	}
}
