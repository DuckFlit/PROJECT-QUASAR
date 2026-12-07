using System;
using Sandbox;

/// <summary>
/// Стойки (стоя / присед / лёжа), скорость движения, тактический спринт, слайд и рыбка.
///
/// Логика стоек в два шага:
///  1) ввод меняет "намерение" (crouchLatched / proneLatched);
///  2) UpdateStance в физике переводит реальную стойку к желаемой, проверяя место над головой.
///     Если встать некуда, игрок остаётся в текущей стойке и встанет сам, когда место появится.
/// </summary>
public sealed partial class FpsPlayer
{
	// намерения игрока
	bool crouchLatched;
	bool proneLatched;

	// удержание приседа → лечь
	TimeSince sinceDuckPress = 999f;
	bool duckHoldArmed;

	// переход между стойками
	TimeUntil stanceBusyUntil;
	bool stanceFromProne;
	bool proneFromDive;
	float eyeSmoothTime = 0.09f;

	// жёсткое приземление
	TimeUntil landingSlowUntil;
	float landingSlowAmount;

	// тактический спринт
	float tacFuel = 1f;
	TimeSince sinceAnySprint = 999f;

	// слайд
	bool isSliding;
	bool slideRequested;
	float slideTime, slideSpeed, slideDecel, slideBlend;
	Vector3 slideDir;
	TimeSince sinceSlideRequest = 999f;
	TimeSince sinceSlideEnd = 999f;

	// рыбка
	bool isDiving;
	bool diveRequested;
	TimeSince sinceDiveStart = 999f;

	public float HeightFor( PlayerStance s ) => s switch
	{
		PlayerStance.Prone => ProneHeight,
		PlayerStance.Crouch => CrouchHeight,
		_ => StandHeight
	};

	public float EyeHeightFor( PlayerStance s ) => s switch
	{
		PlayerStance.Prone => ProneEyeHeight,
		PlayerStance.Crouch => CrouchEyeHeight,
		_ => EyeHeight
	};

	float StanceAccelerationScale => Stance switch
	{
		PlayerStance.Prone => 0.7f,
		PlayerStance.Crouch => 0.9f,
		_ => 1f
	};

	// ===============================================================
	//  ВВОД (кадр)
	// ===============================================================
	void ReadStanceInput()
	{
		var move = Input.AnalogMove;

		// ----- Присед (Ctrl) -----
		if ( Input.Pressed( "Duck" ) )
		{
			sinceDuckPress = 0;
			duckHoldArmed = false;

			if ( isSliding )
			{
				// Повторное нажатие в слайде = отмена слайда (встать и бежать дальше)
				if ( SlideCancelByCrouch && ToggleCrouch )
				{
					EndSlide();
					crouchLatched = false;
				}
			}
			else if ( CanSlideNow() )
			{
				slideRequested = true;
				sinceSlideRequest = 0;
			}
			else if ( isDiving )
			{
				// в полёте присед ничего не меняет
			}
			else if ( ToggleCrouch )
			{
				if ( proneLatched )
				{
					proneLatched = false;
					crouchLatched = true;
				}
				else
				{
					crouchLatched = !crouchLatched;
					duckHoldArmed = EnableProne && CrouchHoldToProneTime > 0.01f;
				}
			}
			else if ( proneLatched )
			{
				// Режим удержания: из положения лёжа присед поднимает (дальше держим = сидим)
				proneLatched = false;
			}
		}

		if ( !ToggleCrouch )
		{
			bool held = Input.Down( "Duck" );

			// Режим удержания: отпустил присед в слайде = встал
			if ( isSliding && !held && SlideCancelByCrouch && sinceSlideRequest > 0.15f )
				EndSlide();

			crouchLatched = held;
		}

		// Удержание приседа → лечь (MW)
		if ( duckHoldArmed )
		{
			if ( !Input.Down( "Duck" ) )
			{
				duckHoldArmed = false;
			}
			else if ( sinceDuckPress >= CrouchHoldToProneTime )
			{
				duckHoldArmed = false;
				proneLatched = true;
				crouchLatched = false;
			}
		}

		// ----- Лечь (Z) -----
		if ( proneActionOk && Input.Pressed( ProneAction ) )
		{
			if ( CanDiveNow() )
			{
				diveRequested = true;
			}
			else if ( isSliding && EnableProne )
			{
				// Слайд → сразу лечь
				EndSlide();
				proneLatched = true;
				crouchLatched = false;
			}
			else if ( proneLatched )
			{
				proneLatched = false;
				crouchLatched = false;
			}
			else if ( EnableProne && !isDiving )
			{
				proneLatched = true;
				crouchLatched = false;
			}
		}

		// ----- Спринт поднимает из приседа и из положения лёжа (MW) -----
		if ( Input.Pressed( "Run" ) && move.x > 0.1f && !isSliding && !isDiving )
		{
			if ( proneLatched || (ToggleCrouch && crouchLatched) )
			{
				proneLatched = false;
				crouchLatched = false;
			}
		}
	}

	// ===============================================================
	//  СТОЙКА (физика)
	// ===============================================================
	PlayerStance DesiredStance
	{
		get
		{
			if ( climb != ClimbState.None ) return PlayerStance.Stand;
			if ( isSliding || isDiving ) return PlayerStance.Crouch;
			if ( proneLatched && EnableProne ) return cc.IsOnGround ? PlayerStance.Prone : PlayerStance.Crouch;
			if ( crouchLatched ) return PlayerStance.Crouch;
			return PlayerStance.Stand;
		}
	}

	void UpdateStance()
	{
		var want = DesiredStance;
		var next = want;

		// Подъём (в enum выше = меньше): проверяем место над головой
		if ( want < Stance && !HasRoomFor( HeightFor( want ) ) )
		{
			if ( want == PlayerStance.Stand && Stance == PlayerStance.Prone && HasRoomFor( CrouchHeight ) )
				next = PlayerStance.Crouch;
			else
				next = Stance;
		}

		if ( next != Stance )
			SetStance( next );

		cc.Height = HeightFor( Stance );
	}

	/// <summary>Есть ли место, чтобы капсула выросла до высоты height. Тонкая "плита" размером с капсулу едет вверх от макушки.</summary>
	bool HasRoomFor( float height )
	{
		float current = HeightFor( Stance );
		if ( height <= current ) return true;

		float r = cc.Radius * 0.9f;
		var slab = new BBox( new Vector3( -r, -r, 0f ), new Vector3( r, r, 1f ) );
		var from = WorldPosition + Vector3.Up * MathF.Max( current - 2f, 2f );
		var to = WorldPosition + Vector3.Up * (height - 1f);

		var tr = TraceBox( slab, from, to );
		return !tr.Hit && !tr.StartedSolid;
	}

	void SetStance( PlayerStance next )
	{
		var prev = Stance;
		Stance = next;

		bool toProne = next == PlayerStance.Prone;
		bool fromProne = prev == PlayerStance.Prone;

		if ( toProne || fromProne )
		{
			float dur;
			if ( toProne ) dur = proneFromDive ? DiveLandRecovery : ProneDownTime;
			else dur = next == PlayerStance.Crouch ? ProneUpTime * 0.75f : ProneUpTime;

			stanceBusyUntil = dur;
			stanceFromProne = fromProne;
			eyeSmoothTime = MathF.Max( dur * 0.35f, 0.05f );

			float f = StanceFeel;
			if ( toProne && !proneFromDive )
			{
				// Опускаемся на колено, потом на руки: проседание, взгляд вниз, перенос веса вбок
				landVelocity -= 55f * f;
				pitchVelocity += 24f * f;
				roll += climbSide * 2f * f;
			}
			else if ( fromProne )
			{
				// Подъём с усилием: голова сначала "клюёт", затем выпрямляемся
				pitchVelocity += 10f * f;
				landVelocity += 25f * f;
				roll -= climbSide * 1.5f * f;
			}

			climbSide = -climbSide;
			proneFromDive = false;

			BroadcastMoveSound( (int)MoveSound.Stance, toProne ? 0.9f : 0.7f );
		}
		else
		{
			stanceFromProne = false;
			eyeSmoothTime = CrouchSmoothTime;

			// Лёгкий "присел на пружинящих ногах"
			if ( next > prev ) landVelocity -= 14f * StanceFeel;
			else landVelocity += 8f * StanceFeel;

			if ( !isSliding )
				BroadcastMoveSound( (int)MoveSound.Stance, 0.35f );
		}
	}

	// ===============================================================
	//  СКОРОСТЬ И БЕГ
	// ===============================================================
	void BuildWishVelocity( float dt )
	{
		var input = Input.AnalogMove;
		if ( LockInput || IsDead ) input = Vector3.Zero;

		bool movingForward = input.x > 0.1f;
		bool tacAvailable = TacticalSprintDuration <= 0f || tacFuel > 0.01f;

		bool wantsRun = !LockInput && !IsDead && Stance == PlayerStance.Stand && DesiredStance == PlayerStance.Stand
			&& !BlockSprint && !HandsUp && !IsRestrained && !IsExhausted && !IsStanceBusy && !isDiving
			&& Input.Down( "Run" ) && (!ForwardOnlySprint || movingForward);

		isFastRunning = wantsRun && fastRunLatched && tacAvailable;
		isRunning = wantsRun && !isFastRunning;

		if ( isRunning || isFastRunning )
		{
			sinceSprint = 0;
			sinceAnySprint = 0;
		}

		float speed;
		if ( isFastRunning ) speed = FastRunSpeed;
		else if ( isRunning ) speed = RunSpeed;
		else if ( Stance == PlayerStance.Prone ) speed = ProneSpeed;
		else if ( Stance == PlayerStance.Crouch ) speed = isSlowWalking ? CrouchSpeed * 0.7f : CrouchSpeed;
		else speed = isSlowWalking ? SlowWalkSpeed : WalkSpeed;

		// Направление: назад и вбок медленнее (не касается бега: он только вперёд)
		var dir = input.WithZ( 0 ).ClampLength( 1f );
		if ( !isRunning && !isFastRunning && dir.Length > 0.01f )
		{
			var n = dir.Normal;
			float back = n.x < 0f ? MathX.Lerp( 1f, BackwardSpeedScale, -n.x ) : 1f;
			float side = MathX.Lerp( 1f, StrafeSpeedScale, MathF.Abs( n.y ) );
			speed *= MathF.Min( back, side );
		}

		// Модификаторы
		speed *= MoveSpeedMultiplier;
		speed *= WeaponSpeedScale;
		if ( IsRestrained ) speed *= RestrainedSpeedScale;
		else if ( HandsUp ) speed *= HandsUpSpeedScale;
		speed *= MathX.Lerp( 1f, LeanMoveSpeedScale, MathF.Abs( sideLean ) );
		if ( IsExhausted ) speed *= ExhaustedSpeedScale;
		if ( IsStanceBusy ) speed *= 0.25f;
		if ( landingSlowUntil > 0f ) speed *= 1f - landingSlowAmount * MathX.Clamp( landingSlowUntil / 0.5f, 0f, 1f );

		wishVelocity = Rotation.FromYaw( EyeAngles.yaw ) * dir;
		wishVelocity = wishVelocity.WithZ( 0 ) * speed;
		moveSpeedCap = speed;
	}

	float moveSpeedCap = 120f;

	/// <summary>
	/// Порог трения (stopSpeed) под текущую скорость стойки. Стандартные 140 гасили разгон на малых скоростях:
	/// лёжа (40) и в медленном приседе трение съедало больше, чем добавлял разгон, и игрок стоял на месте.
	/// </summary>
	float GroundStopSpeed => MathX.Clamp( moveSpeedCap * 0.75f, 15f, 140f );

	void UpdateTacticalSprint( float dt )
	{
		if ( TacticalSprintDuration <= 0f )
		{
			tacFuel = 1f;
			return;
		}

		if ( isFastRunning )
		{
			tacFuel -= dt / TacticalSprintDuration;
			if ( tacFuel <= 0f )
			{
				tacFuel = 0f;
				fastRunLatched = false; // переходим на обычный бег, как в MW
			}
		}
		else if ( !isRunning && sinceAnySprint > TacticalSprintRechargeDelay )
		{
			tacFuel = MathF.Min( 1f, tacFuel + dt / MathF.Max( TacticalSprintRechargeTime, 0.1f ) );
		}
	}

	// ===============================================================
	//  СЛАЙД
	// ===============================================================
	bool CanSlideNow()
	{
		if ( !EnableSlide || IsExhausted || isSliding || isDiving ) return false;
		if ( climb != ClimbState.None || !cc.IsOnGround ) return false;
		if ( sinceSlideEnd < SlideCooldown ) return false;
		if ( Stance != PlayerStance.Stand ) return false;
		if ( !(isRunning || isFastRunning) && sinceSprint > 0.25f ) return false;
		return cc.Velocity.WithZ( 0 ).Length >= SlideMinSpeed;
	}

	void TryStartSlide()
	{
		if ( !slideRequested ) return;
		slideRequested = false;

		if ( sinceSlideRequest > 0.2f || !CanSlideNow() ) return;

		var flat = cc.Velocity.WithZ( 0 );
		float h = flat.Length;

		isSliding = true;
		slideTime = SlideDuration;
		slideDir = flat.Normal;
		slideSpeed = MathF.Min( MathF.Max( h * SlideBoost, SlideMinSpeed ), FastRunSpeed * 1.1f );
		slideDecel = MathF.Max( 1f, (slideSpeed - CrouchSpeed) / MathF.Max( SlideDuration, 0.2f ) );

		// После слайда остаёмся в приседе (MW). В режиме удержания решает клавиша.
		if ( ToggleCrouch ) crouchLatched = true;

		landVelocity = -40f * LandingImpact;
		SpendStamina( SlideStaminaCost );
		BroadcastMoveSound( (int)MoveSound.Slide, 1f );
	}

	void UpdateSlide( float dt )
	{
		slideTime -= dt;

		var wishDir = wishVelocity.WithZ( 0 );
		if ( wishDir.Length > 1f )
			slideDir = Vector3.Lerp( slideDir, wishDir.Normal, MathF.Min( dt * SlideSteer, 1f ) ).Normal;

		slideSpeed = MathF.Max( 0f, slideSpeed - slideDecel * dt );
		cc.Velocity = slideDir * slideSpeed;

		if ( slideTime <= 0f || slideSpeed <= CrouchSpeed * 1.05f )
			EndSlide();
	}

	void EndSlide()
	{
		if ( !isSliding ) return;
		isSliding = false;
		sinceSlideEnd = 0;
	}

	// ===============================================================
	//  РЫБКА (dolphin dive): бросок вперёд с бега в положение лёжа
	// ===============================================================
	bool CanDiveNow()
	{
		if ( !EnableDive || !EnableProne || IsExhausted || isDiving || isSliding ) return false;
		if ( climb != ClimbState.None || !cc.IsOnGround ) return false;
		if ( Stance != PlayerStance.Stand || !(isRunning || isFastRunning) ) return false;
		if ( Stamina < DiveStaminaCost * 0.5f ) return false;
		return cc.Velocity.WithZ( 0 ).Length >= DiveMinSpeed;
	}

	void TryStartDive()
	{
		if ( !diveRequested ) return;
		diveRequested = false;
		if ( !CanDiveNow() ) return;

		var flat = cc.Velocity.WithZ( 0 );
		var dir = flat.Length > 1f ? flat.Normal : Rotation.FromYaw( EyeAngles.yaw ).Forward;
		float speed = MathF.Max( flat.Length, DiveForwardSpeed );

		isDiving = true;
		sinceDiveStart = 0;
		proneLatched = true;
		crouchLatched = false;
		fastRunLatched = false;

		cc.Punch( Vector3.Up * DiveUpSpeed );
		cc.Velocity = (dir * speed).WithZ( cc.Velocity.z );

		// Толчок ногами: голова уходит вниз-вперёд
		landVelocity = -35f * LandingImpact;
		pitchVelocity += 18f * LandingPitchKick;

		SpendStamina( DiveStaminaCost );
		BroadcastMoveSound( (int)MoveSound.Jump, 1.1f );
		BroadcastMoveSound( (int)MoveSound.Stance, 1f );
	}

	void EndDive()
	{
		if ( !isDiving ) return;
		isDiving = false;

		// Падение на грудь: гасим скорость, дальше тормозит трение
		cc.Velocity = cc.Velocity.WithZ( 0 ) * DiveLandKeepSpeed;
		proneFromDive = proneLatched; // если в полёте нажали прыжок, приземляемся в присед
	}
}
