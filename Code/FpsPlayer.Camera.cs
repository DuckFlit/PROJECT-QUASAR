using System;
using Sandbox;

/// <summary>
/// Камера от первого лица: "голова живого человека".
/// Походка зависит от стойки (шаг, утиный шаг, ползание), пружины приземления и смены стойки,
/// инерция корпуса, дыхание, наклоны Q/E с проверкой стен.
/// </summary>
public sealed partial class FpsPlayer
{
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
	float idleFx;
	float fov;
	float roll;
	float diveBlend;
	float busyBlend;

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

		float speedRatio = MathX.Clamp( h / RunSpeed, 0f, 1.5f );
		bool walking = !climbing && !isSliding && !isDiving && cc.IsOnGround && h > (Stance == PlayerStance.Prone ? 6f : 20f);

		// ===== Профиль походки по стойке =====
		crawlBlend = MathX.Lerp( crawlBlend, Stance == PlayerStance.Prone ? 1f : 0f, MathF.Min( dt * 6f, 1f ) );
		float crouchK = Stance == PlayerStance.Crouch ? 1f : 0f;
		float slowK = isSlowWalking ? 0.6f : 1f;

		// ===== Походка =====
		float gaitTarget = walking ? (Stance == PlayerStance.Prone ? MathX.Clamp( h / MathF.Max( ProneSpeed, 1f ), 0f, 1.2f ) : speedRatio) : 0f;
		gait = MathX.Lerp( gait, gaitTarget, MathF.Min( dt * 5f, 1f ) );

		if ( walking )
			stridePhase += StrideRate( h, Stance ) * dt;

		float g = gait * GaitIntensity * slowK;
		float s = MathF.Sin( stridePhase );
		float c = MathF.Cos( stridePhase );
		float arch = MathF.Abs( s ) - 0.637f;

		// Шаг стоя / в приседе
		var walkPos = new Vector3(
			s * 0.9f * (1f + 0.4f * crouchK),
			MathF.Sin( stridePhase * 2f ) * 0.3f,
			arch * 1.6f * (1f - 0.45f * crouchK) );

		var walkRot = new Vector3(
			-arch * 0.9f,
			c * 0.35f,
			s * 0.55f * (1f + 0.5f * crouchK) );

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
				float impact = Stance == PlayerStance.Prone ? 0.35f : isSlowWalking ? 0.5f : 1f;
				landVelocity -= 12f * StepImpact * gait * impact;
				pitchVelocity += 4f * StepImpact * gait * impact;
				PlayFootstep( step & 1, speedRatio, Stance, isSlowWalking );
			}
		}

		// ===== Покой и дыхание =====
		float idleTarget = (!climbing && !isSliding && !isDiving && cc.IsOnGround) ? 1f - MathX.Clamp( h / 40f, 0f, 1f ) : 0f;
		idleFx = MathX.Lerp( idleFx, idleTarget, MathF.Min( dt * 3f, 1f ) );
		float ib = IdleLife * idleFx;

		// Учащённое дыхание при низкой стамине; лёжа дыхание "приподнимает" голову сильнее
		float exhaustFactor = IsExhausted ? 1f : MathX.Clamp( 1f - Stamina / 35f, 0f, 1f );
		float breatheFreq = MathX.Lerp( 1.3f, 3.6f, exhaustFactor );
		float breatheAmp = MathX.Lerp( 1f, 3.2f, exhaustFactor ) * (1f + 0.6f * crawlBlend);
		float breathe = MathF.Sin( t * breatheFreq ) * breatheAmp;

		float shift = MathF.Sin( t * 0.45f ) + 0.5f * MathF.Sin( t * 0.83f + 1.1f );
		float shiftK = 1f - 0.7f * crawlBlend; // лёжа перенос веса почти не виден

		float idleUp = breathe * 0.12f * ib;
		float idleSide = shift * 0.25f * ib * shiftK;
		float idlePitch = breathe * 0.06f * ib;
		float idleRoll = shift * 0.12f * ib * shiftK;
		float idleYaw = MathF.Sin( t * 0.31f ) * 0.10f * ib;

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

		// ===== Инерция =====
		smoothVel = Vector3.Lerp( smoothVel, vel, MathF.Min( dt * 4f, 1f ) );
		var inertiaLocal = yawRot.Inverse * (vel - smoothVel);
		float inertiaK = InertiaAmount * (1f - 0.6f * crawlBlend);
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
		float targetFov = BaseFov + (isFastRunning ? FastRunFovBoost : isRunning ? RunFovBoost : 0f)
			+ climbFov + 4f * slideBlend + 6f * diveBlend;
		fov = MathX.Lerp( fov, targetFov, MathF.Min( dt * 6f, 1f ) );

		// ===== Крен: стрейф + наклон в повороте =====
		yawRateSmooth = MathX.Lerp( yawRateSmooth, yawRate, MathF.Min( dt * 8f, 1f ) );
		float strafe = Vector3.Dot( cc.Velocity, yawRot.Right ) / FastRunSpeed;
		float bank = MathX.Clamp( -yawRateSmooth * 0.003f, -1.5f, 1.5f ) * MathX.Clamp( speedRatio, 0f, 1f ) * TurnBank;
		roll = MathX.Lerp( roll, strafe * StrafeRoll * (1f - crawlBlend) + bank, MathF.Min( dt * 6f, 1f ) );

		// ===== Сглаживание высоты камеры (ступеньки / переступание) =====
		if ( climbing )
		{
			smoothZ = WorldPosition.z;
		}
		else
		{
			// На земле мягко переплываем пороги; в воздухе почти мгновенно, чтобы прыжок был отзывчивым
			float zSmooth = cc.IsOnGround ? MathF.Max( StepSmoothTime, 0.01f ) : 0.015f;
			float zk = 1f - MathF.Exp( -dt / zSmooth );
			smoothZ = MathX.Lerp( smoothZ, WorldPosition.z, zk );
		}

		// Высота глаз по стойке; переход в лёжку идёт медленнее (время задаёт SetStance)
		float targetEye = EyeHeightFor( Stance );
		float ek = 1f - MathF.Exp( -dt / MathF.Max( eyeSmoothTime, 0.01f ) );
		currentEyeHeight = MathX.Lerp( currentEyeHeight, targetEye, ek );

		var camBase = WorldPosition.WithZ( smoothZ );
		var anchor = camBase + Vector3.Up * currentEyeHeight; // голова без покачиваний и наклонов

		// ===== Наклон Q/E (с проверкой стены) =====
		bool leanAllowed = !climbing && !isSliding && !isDiving && !isRunning && !isFastRunning && !IsStanceBusy && !IsDead;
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
		var camPos = camBase
			+ Vector3.Up * (currentEyeHeight + gaitPos.z + landOffset + idleUp - leanDown + climbCamPos.z - 3f * slideBlend - leanDip - 2f * busyBlend)
			+ yawRot.Right * (gaitPos.x + idleSide + climbCamPos.x + leanOffset + busySway * 0.6f)
			+ yawRot.Forward * (gaitPos.y + leanForward + climbCamPos.y + 2f * diveBlend)
			+ inertiaOffset;

		// Камера не лезет в стены и в пол (лёжа это особенно важно)
		if ( CameraCollision && (camPos - anchor).Length > 0.5f )
		{
			var ctr = TraceSphere( anchor, camPos, CameraCollisionRadius );
			if ( !ctr.StartedSolid && ctr.Hit )
				camPos = ctr.EndPosition;
		}

		cam.WorldPosition = camPos;

		float finalPitch = MathX.Clamp(
			EyeAngles.pitch + lagPitch + pitchOffset + inertiaPitch + gaitRot.x + idlePitch + climbCamRot.x
				+ 2.5f * slideBlend + 4f * diveBlend + 1.5f * busyBlend,
			-89f, 89f );

		cam.WorldRotation = new Angles(
			finalPitch,
			EyeAngles.yaw + lagYaw + gaitRot.y + idleYaw + climbCamRot.y,
			roll + gaitRot.z + idleRoll + climbCamRot.z + leanRollNow + busySway ).ToRotation();

		cam.FieldOfView = fov;
	}
}
