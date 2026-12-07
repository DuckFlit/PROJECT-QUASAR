using System;
using Sandbox;

/// <summary>
/// Камера от первого лица: "голова живого человека" в духе MW2019.
///  - походка зависит от стойки и темпа: шаг, утиный шаг, ползание, бег, тактический спринт (сильнее и с креном)
///  - пружины: прыжок, приземление, смена стойки, удары сердца при ранении
///  - инерция корпуса, крен на стрейфе и в повороте, наклон в слайде
///  - тряска (trauma): попадания, падения; AddShake() для взрывов и оружия
///  - камера смерти: падение на землю с креном
///  - CameraMotion: общий множитель движения камеры (настройка доступности, как в MW)
/// </summary>
public sealed partial class FpsPlayer
{
	/// <summary>Общая сила движения камеры (походка, крен, тряска, инерция). 0 = статичная камера.</summary>
	[Property, Group( "Head Feel" ), Range( 0f, 1.5f )] public float CameraMotion { get; set; } = 1f;

	/// <summary>Насколько тактический спринт раскачивает голову сильнее обычного бега.</summary>
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float TacticalSprintSway { get; set; } = 1f;

	/// <summary>Крен камеры в слайде, градусы.</summary>
	[Property, Group( "Head Feel" ), Range( 0f, 12f )] public float SlideTilt { get; set; } = 6f;

	/// <summary>Сила тряски от попаданий и падений.</summary>
	[Property, Group( "Head Feel" ), Range( 0f, 2f )] public float ShakeIntensity { get; set; } = 1f;

	/// <summary>
	/// Тряска камеры (0..1, складывается). Сила ощущается как квадрат: 0.3 = лёгкая, 1 = сильная.
	/// Для взрывов: AddShake( 1 - distance / radius ).
	/// </summary>
	public void AddShake( float amount )
	{
		trauma = MathX.Clamp( trauma + amount, 0f, 1f );
	}

	// наклоны
	float leanInput;
	float leanToggleState;
	float sideLean;

	// походка
	float stridePhase;
	float gait;
	int lastStep = -1;
	Vector3 gaitPos;
	Vector3 gaitRot;
	float crawlBlend;

	// корпус
	float sprintBlend;
	float tacBlend;
	float idleFx;
	float fov;
	float roll;
	float diveBlend;
	float busyBlend;
	float slideRoll;

	// тряска
	float trauma;
	float shakeTime;

	// смерть
	float deathCamBlend;

	// взгляд
	float lagYaw, lagPitch;
	float yawRate, yawRateSmooth;

	// пружины
	float landOffset, landVelocity;
	float pitchOffset, pitchVelocity;

	// высота
	float currentEyeHeight;
	float smoothZ;

	void ReadLeanInput()
	{
		if ( !EnableLean || !leanActionsOk )
		{
			leanInput = 0f;
			return;
		}

		if ( ToggleLean )
		{
			if ( Input.Pressed( LeanLeftAction ) ) leanToggleState = leanToggleState < -0.5f ? 0f : -1f;
			if ( Input.Pressed( LeanRightAction ) ) leanToggleState = leanToggleState > 0.5f ? 0f : 1f;

			// Спринт сбрасывает зафиксированный наклон
			if ( isRunning || isFastRunning ) leanToggleState = 0f;
			leanInput = leanToggleState;
			return;
		}

		leanInput = 0f;
		if ( Input.Down( LeanLeftAction ) ) leanInput -= 1f;
		if ( Input.Down( LeanRightAction ) ) leanInput += 1f;
	}

	/// <summary>Общая формула частоты шагов: используется и для своей камеры, и для шагов чужих игроков.</summary>
	float StrideRate( float horizontalSpeed, PlayerStance stance )
	{
		float baseRate = 5.4f * MathF.Pow( MathF.Max( horizontalSpeed, 1f ) / WalkSpeed, 0.6f );
		return stance switch
		{
			PlayerStance.Prone => baseRate * 1.35f,  // короткие толчки локтями
			PlayerStance.Crouch => baseRate * 1.1f,  // утиный шаг чаще
			_ => baseRate
		};
	}

	/// <summary>Гладкий псевдошум -1..1 (сумма несоизмеримых синусов): для тряски без рывков.</summary>
	static float Noise( float t, float seed )
	{
		return (MathF.Sin( t * 1.0f + seed ) + MathF.Sin( t * 2.37f + seed * 1.7f ) * 0.6f + MathF.Sin( t * 4.11f + seed * 2.3f ) * 0.3f) / 1.9f;
	}

	void UpdateCamera()
	{
		var cam = Scene.Camera;
		if ( cam is null ) return;

		float dt = Time.Delta;
		float t = Time.Now;
		var vel = cc.Velocity.WithZ( 0 );
		float h = vel.Length;
		var yawRot = Rotation.FromYaw( EyeAngles.yaw );
		bool climbing = climb != ClimbState.None;
		bool dead = Life != LifeState.Alive;
		float m = CameraMotion;

		float speedRatio = MathX.Clamp( h / RunSpeed, 0f, 1.5f );
		bool walking = !dead && !climbing && !isSliding && !isDiving && cc.IsOnGround && h > (Stance == PlayerStance.Prone ? 6f : 20f);

		// ===== Смерть: камера падает на землю =====
		if ( dead )
		{
			float fall = MathX.Clamp( sinceDown / 0.9f, 0f, 1f );
			deathCamBlend = fall * fall * (3f - 2f * fall);
		}
		else
		{
			// После подъёма голова "встаёт" плавно
			deathCamBlend = MathF.Max( 0f, deathCamBlend - dt * 1.1f );
		}

		// ===== Профиль походки по стойке и темпу =====
		crawlBlend = MathX.Lerp( crawlBlend, Stance == PlayerStance.Prone ? 1f : 0f, MathF.Min( dt * 6f, 1f ) );
		float crouchK = Stance == PlayerStance.Crouch ? 1f : 0f;
		float slowK = isSlowWalking ? 0.6f : 1f;
		tacBlend = MathX.Lerp( tacBlend, isFastRunning && cc.IsOnGround ? 1f : 0f, MathF.Min( dt * 5f, 1f ) );
		float tac = tacBlend * TacticalSprintSway;

		// ===== Походка =====
		float gaitTarget = walking ? (Stance == PlayerStance.Prone ? MathX.Clamp( h / MathF.Max( ProneSpeed, 1f ), 0f, 1.2f ) : speedRatio) : 0f;
		gait = MathX.Lerp( gait, gaitTarget, MathF.Min( dt * 5f, 1f ) );

		if ( walking )
			stridePhase += StrideRate( h, Stance ) * dt;

		float g = gait * GaitIntensity * slowK * m;
		float s = MathF.Sin( stridePhase );
		float c = MathF.Cos( stridePhase );
		float arch = MathF.Abs( s ) - 0.637f;

		// Шаг стоя / в приседе / на бегу. Тактический спринт: корпус раскачивается и кренится сильнее (MW)
		var walkPos = new Vector3(
			s * 0.9f * (1f + 0.4f * crouchK + 0.7f * tac),
			MathF.Sin( stridePhase * 2f ) * 0.3f,
			arch * 1.6f * (1f - 0.45f * crouchK + 0.35f * tac) );

		var walkRot = new Vector3(
			-arch * 0.9f * (1f + 0.4f * tac),
			c * 0.35f * (1f + 1.2f * tac),
			s * 0.55f * (1f + 0.5f * crouchK + 1.6f * tac) );

		// Ползание: корпус перекатывается с локтя на локоть, голова "толкается" вперёд
		float push = MathF.Max( 0f, MathF.Sin( stridePhase * 2f ) );
		var crawlPos = new Vector3( s * 1.4f, push * 1.2f, arch * 0.5f );
		var crawlRot = new Vector3( -push * 1.1f, c * 1.1f, s * 2.4f );

		var gaitPosTarget = Vector3.Lerp( walkPos, crawlPos, crawlBlend ) * g;
		var gaitRotTarget = Vector3.Lerp( walkRot, crawlRot, crawlBlend ) * g;

		float hk = 1f - MathF.Exp( -dt / MathF.Max( HeadSmoothTime, 0.001f ) );
		gaitPos = Vector3.Lerp( gaitPos, gaitPosTarget, hk );
		gaitRot = Vector3.Lerp( gaitRot, gaitRotTarget, hk );

		if ( walking )
		{
			int step = (int)MathF.Floor( stridePhase / MathF.PI );
			if ( step != lastStep )
			{
				lastStep = step;
				float impact = Stance == PlayerStance.Prone ? 0.35f : isSlowWalking ? 0.5f : 1f + 0.5f * tac;
				landVelocity -= 12f * StepImpact * gait * impact;
				pitchVelocity += 4f * StepImpact * gait * impact;
				roll += ((step & 1) == 0 ? 1f : -1f) * 0.3f * StepImpact * gait * impact * m; // перенос веса с ноги на ногу
				PlayFootstep( step & 1, speedRatio, Stance, isSlowWalking );
			}
		}

		// ===== Покой и дыхание =====
		float idleTarget = (!dead && !climbing && !isSliding && !isDiving && cc.IsOnGround) ? 1f - MathX.Clamp( h / 40f, 0f, 1f ) : 0f;
		idleFx = MathX.Lerp( idleFx, idleTarget, MathF.Min( dt * 3f, 1f ) );
		float ib = IdleLife * idleFx * m;

		// Учащённое дыхание при усталости и ранении; лёжа дыхание "приподнимает" голову сильнее
		float hpFrac = MathX.Clamp( Health / MathF.Max( MaxHealth, 1f ), 0f, 1f );
		float lowHp = dead ? 0f : MathX.Clamp( (0.4f - hpFrac) / 0.4f, 0f, 1f );
		float exhaustFactor = MathF.Max( IsExhausted ? 1f : MathX.Clamp( 1f - Stamina / 35f, 0f, 1f ), lowHp * 0.8f );
		float breatheFreq = MathX.Lerp( 1.3f, 3.6f, exhaustFactor );
		float breatheAmp = MathX.Lerp( 1f, 3.2f, exhaustFactor ) * (1f + 0.6f * crawlBlend);
		float breathe = MathF.Sin( t * breatheFreq ) * breatheAmp;

		float shift = MathF.Sin( t * 0.45f ) + 0.5f * MathF.Sin( t * 0.83f + 1.1f );
		float shiftK = (1f - 0.7f * crawlBlend) * (1f + lowHp * 1.5f); // раненого шатает

		float idleUp = breathe * 0.12f * ib;
		float idleSide = shift * 0.25f * ib * shiftK;
		float idlePitch = breathe * 0.06f * ib;
		float idleRoll = shift * 0.12f * ib * shiftK;
		float idleYaw = MathF.Sin( t * 0.31f ) * 0.10f * ib * (1f + lowHp);

		// ===== Прыжок: выпрямление после приседа =====
		if ( jumpExtendPending && sinceJumpStart > 0.08f )
		{
			landVelocity += 65f * LandingImpact;
			pitchVelocity -= 12f * LandingPitchKick;
			jumpExtendPending = false;
		}

		// ===== Пружины =====
		float sdt = MathF.Min( dt, 0.033f );
		landVelocity += (-140f * landOffset - 20f * landVelocity) * sdt;
		landOffset += landVelocity * sdt;

		pitchVelocity += (-110f * pitchOffset - 21f * pitchVelocity) * sdt;
		pitchOffset += pitchVelocity * sdt;

		// ===== Тряска (trauma²) =====
		trauma = MathF.Max( 0f, trauma - dt * 1.3f );
		shakeTime += dt * (14f + 10f * trauma);
		float sh = trauma * trauma * ShakeIntensity * m;
		var shakeRot = new Vector3( Noise( shakeTime, 1.3f ) * 2.4f, Noise( shakeTime, 7.1f ) * 2.2f, Noise( shakeTime, 3.7f ) * 3.2f ) * sh;
		var shakePos = new Vector3( Noise( shakeTime, 5.5f ), Noise( shakeTime, 9.2f ), Noise( shakeTime, 2.4f ) ) * 0.8f * sh;

		// ===== Инерция =====
		smoothVel = Vector3.Lerp( smoothVel, vel, MathF.Min( dt * 4f, 1f ) );
		var inertiaLocal = yawRot.Inverse * (vel - smoothVel);
		float inertiaK = InertiaAmount * (1f - 0.6f * crawlBlend) * m;
		var inertiaOffset = yawRot * (-inertiaLocal * 0.010f * inertiaK);
		float inertiaPitch = MathX.Clamp( inertiaLocal.x * 0.006f * inertiaK, -1.2f, 1.2f );

		// ===== Наклон корпуса на бегу =====
		float sprintTarget = (!climbing && isFastRunning) ? 1f : (!climbing && isRunning) ? 0.55f : 0f;
		sprintBlend = MathX.Lerp( sprintBlend, cc.IsOnGround || climbing ? sprintTarget : sprintBlend, MathF.Min( dt * 3.5f, 1f ) );
		float leanForward = sprintBlend * 1.6f * SprintLean;
		float leanDown = sprintBlend * 1.2f * SprintLean;

		// ===== Слайд / рыбка =====
		slideBlend = MathX.Lerp( slideBlend, isSliding ? 1f : 0f, MathF.Min( dt * 8f, 1f ) );
		diveBlend = MathX.Lerp( diveBlend, isDiving ? 1f : 0f, MathF.Min( dt * 7f, 1f ) );

		// Слайд: камера заваливается на бок (в сторону, противоположную сносу; прямо: влево)
		float slideSide = isSliding ? Vector3.Dot( slideDir, yawRot.Right ) : 0f;
		float slideSign = MathF.Abs( slideSide ) > 0.25f ? -MathF.Sign( slideSide ) : -1f;
		slideRoll = MathX.Lerp( slideRoll, isSliding ? slideSign * SlideTilt : 0f, MathF.Min( dt * 7f, 1f ) );

		// ===== Переход в лёжку и обратно: усилие и покачивание =====
		float busyTarget = IsStanceBusy && (Stance == PlayerStance.Prone || stanceFromProne) ? 1f : 0f;
		busyBlend = MathX.Lerp( busyBlend, busyTarget, MathF.Min( dt * 10f, 1f ) );
		float busySway = MathF.Sin( t * 7f ) * busyBlend * StanceFeel;

		// ===== Анимация камеры при вольте и перелазке (плавно к цели) =====
		float ck = 1f - MathF.Exp( -dt / 0.09f );
		climbCamPos = Vector3.Lerp( climbCamPos, climbCamPosT, ck );
		climbCamRot = Vector3.Lerp( climbCamRot, climbCamRotT, ck );
		climbFov = MathX.Lerp( climbFov, climbFovT, ck );

		// ===== FOV =====
		float flat = IsFlatlined ? MathX.Clamp( (sinceDown - DyingDuration) / 2f, 0f, 1f ) : 0f;
		float targetFov = BaseFov + (isFastRunning ? FastRunFovBoost : isRunning ? RunFovBoost : 0f)
			+ climbFov + 4f * slideBlend + 6f * diveBlend
			- 4f * lowHp - 8f * flat; // туннельное зрение
		fov = MathX.Lerp( fov, targetFov, MathF.Min( dt * 6f, 1f ) );

		// ===== Крен: стрейф + наклон в повороте =====
		yawRateSmooth = MathX.Lerp( yawRateSmooth, yawRate, MathF.Min( dt * 8f, 1f ) );
		float strafe = Vector3.Dot( cc.Velocity, yawRot.Right ) / FastRunSpeed;
		float bank = MathX.Clamp( -yawRateSmooth * 0.003f, -1.5f, 1.5f ) * MathX.Clamp( speedRatio, 0f, 1f ) * TurnBank;
		roll = MathX.Lerp( roll, (strafe * StrafeRoll * (1f - crawlBlend) + bank) * m, MathF.Min( dt * 6f, 1f ) );

		// ===== Сглаживание высоты камеры (ступеньки / переступание) =====
		if ( climbing )
		{
			smoothZ = WorldPosition.z;
		}
		else
		{
			float zSmooth = cc.IsOnGround ? MathF.Max( StepSmoothTime, 0.01f ) : 0.015f;
			float zk = 1f - MathF.Exp( -dt / zSmooth );
			smoothZ = MathX.Lerp( smoothZ, WorldPosition.z, zk );
		}

		// Высота глаз по стойке; переход в лёжку идёт медленнее (время задаёт SetStance)
		float targetEye = EyeHeightFor( Stance );
		float ek = 1f - MathF.Exp( -dt / MathF.Max( eyeSmoothTime, 0.01f ) );
		currentEyeHeight = MathX.Lerp( currentEyeHeight, targetEye, ek );

		// Смерть: голова у земли
		float eyeNow = MathX.Lerp( currentEyeHeight, 9f, deathCamBlend );

		var camBase = WorldPosition.WithZ( smoothZ );
		var anchor = camBase + Vector3.Up * eyeNow; // голова без покачиваний и наклонов

		// ===== Наклон Q/E (с проверкой стены) =====
		bool leanAllowed = !climbing && !isSliding && !isDiving && !isRunning && !isFastRunning && !IsStanceBusy && !dead;
		float leanTarget = leanAllowed ? leanInput : 0f;
		float lk = 1f - MathF.Exp( -dt / MathF.Max( LeanSmoothTime, 0.01f ) );
		sideLean = MathX.Lerp( sideLean, leanTarget, lk );

		float leanDist = MathX.Lerp( LeanDistance, ProneLeanDistance, crawlBlend );
		float leanOffset = sideLean * leanDist;
		if ( MathF.Abs( leanOffset ) > 0.5f )
		{
			float want = MathF.Abs( leanOffset );
			var dir = yawRot.Right * MathF.Sign( leanOffset );
			var ltr = TraceSphere( anchor, anchor + dir * (want + 4f), 5f );

			if ( ltr.StartedSolid )
				want = 0f;
			else if ( ltr.Hit )
				want = MathF.Min( want, MathF.Max( 0f, (ltr.EndPosition - anchor).Length - 1f ) );

			leanOffset = MathF.Sign( leanOffset ) * want;
		}

		float leanRollMax = MathX.Lerp( LeanRoll, LeanRoll * 0.5f, crawlBlend );
		float leanRollNow = (leanDist > 0.01f ? leanOffset / leanDist : 0f) * leanRollMax;
		float leanDip = MathF.Abs( sideLean ) * 1.5f * (1f - crawlBlend);

		// ===== Применяем =====
		float life = 1f - deathCamBlend; // у упавшего походка/дыхание/наклоны гаснут
		var camPos = camBase
			+ Vector3.Up * (eyeNow + (gaitPos.z + idleUp - leanDown + climbCamPos.z - 3f * slideBlend - leanDip - 2f * busyBlend) * life + landOffset + shakePos.z)
			+ yawRot.Right * ((gaitPos.x + idleSide + climbCamPos.x + leanOffset + busySway * 0.6f) * life + shakePos.x)
			+ yawRot.Forward * ((gaitPos.y + leanForward + climbCamPos.y + 2f * diveBlend) * life + shakePos.y)
			+ inertiaOffset * life;

		// Камера не лезет в стены и в пол (лёжа и при смерти это особенно важно)
		if ( CameraCollision && (camPos - anchor).Length > 0.5f )
		{
			var ctr = TraceSphere( anchor, camPos, CameraCollisionRadius );
			if ( !ctr.StartedSolid && ctr.Hit )
				camPos = ctr.EndPosition;
		}

		cam.WorldPosition = camPos;

		// Камера смерти: лёг на бок, взгляд чуть вниз
		float deathRoll = deathRollSide * 68f * deathCamBlend;
		float deathPitch = 14f * deathCamBlend;

		float finalPitch = MathX.Clamp(
			EyeAngles.pitch * life + deathPitch + lagPitch + pitchOffset + shakeRot.x
				+ (inertiaPitch + gaitRot.x + idlePitch + climbCamRot.x + 2.5f * slideBlend + 4f * diveBlend + 1.5f * busyBlend) * life,
			-89f, 89f );

		cam.WorldRotation = new Angles(
			finalPitch,
			EyeAngles.yaw + lagYaw + shakeRot.y + (gaitRot.y + idleYaw + climbCamRot.y) * life,
			deathRoll + shakeRot.z + (roll + gaitRot.z + idleRoll + climbCamRot.z + leanRollNow + busySway + slideRoll * m) * life ).ToRotation();

		cam.FieldOfView = fov * WeaponFovScale;
		PlaceWeaponViewModel( cam, Time.Delta );
	}
}
