using System;
using Sandbox;

/// <summary>
/// Вольт (перепрыгнуть низкое и тонкое) и перелазка (забраться на уступ).
/// Срабатывает по прыжку, если впереди подходящее препятствие. Траекторию ведёт код, камера играет "усилие".
/// </summary>
public sealed partial class FpsPlayer
{
	enum ClimbState { None, Vault, Mantle }
	enum ClimbProbe { None, TooFar, Started }

	ClimbState climb = ClimbState.None;
	float climbT, climbDuration, climbExitSpeed;
	float climbSide = 1f;
	Vector3 climbDir;
	Vector3 cW0, cW1, cW2, cPc;
	bool climbPending;

	// анимация камеры от первого лица (цель и сглаженное значение)
	Vector3 climbCamPosT, climbCamRotT;  // pos: x вправо, y вперёд, z вверх | rot: pitch, yaw, roll
	float climbFovT;
	Vector3 climbCamPos, climbCamRot;
	float climbFov;

	string lastDbg;
	TimeSince sinceDbg = 999f;

	float EffectiveMinObstacleHeight
	{
		get
		{
			// Всё, что ниже автошага, обрабатывает CharacterController. Вольт начинается сразу выше.
			float stepH = EnableAutoStep ? AutoStepMaxHeight : cc.StepHeight;
			return MathF.Max( MinObstacleHeight, stepH + 1f );
		}
	}

	bool HasHeadroom( Vector3 groundPoint )
	{
		var r = TraceRay( groundPoint + Vector3.Up * 2f, groundPoint + Vector3.Up * MathF.Max( StandHeight, 64f ) );
		return !r.Hit;
	}

	void Dbg( string msg )
	{
		if ( !DebugClimb ) return;
		if ( msg == lastDbg && sinceDbg < 0.6f ) return;
		lastDbg = msg;
		sinceDbg = 0;
		Log.Info( "[Climb] " + msg );
	}

	/// <summary>
	/// Ищет препятствие впереди. Низкое и тонкое: вольт. Высокое или толстое: перелазка.
	/// Если препятствие найдено, но далеко: TooFar (прыжок откладывается, пока подходим).
	/// </summary>
	ClimbProbe TryStartClimb()
	{
		if ( !EnableClimbing || climb != ClimbState.None ) return ClimbProbe.None;

		if ( Stance == PlayerStance.Prone || IsStanceBusy || isDiving || IsDead )
		{
			Dbg( "лёжа, в рыбке или в переходе стойки лезть нельзя" );
			return ClimbProbe.None;
		}

		var input = LockInput ? Vector3.Zero : Input.AnalogMove;
		if ( input.x < 0.1f )
		{
			Dbg( "не иду вперёд (зажми W)" );
			return ClimbProbe.None;
		}

		var fwd = Rotation.FromYaw( EyeAngles.yaw ).Forward;
		var up = Vector3.Up;
		var origin = WorldPosition;
		float r = cc.Radius;
		float minH = EffectiveMinObstacleHeight;
		float near = r + ReachDistance;
		float far = near + ApproachDistance;

		// 1) стена перед нами
		var from = origin + up * minH;
		var wall = TraceRay( from, from + fwd * far );
		if ( !wall.Hit || wall.StartedSolid )
		{
			Dbg( "впереди нет стены на высоте " + minH.ToString( "F0" ) + " (дальность " + far.ToString( "F0" ) + ")" );
			return ClimbProbe.None;
		}

		if ( MathF.Abs( wall.Normal.z ) > 0.3f )
		{
			Dbg( "препятствие не стена (скат или пол)" );
			return ClimbProbe.None;
		}

		if ( Vector3.Dot( wall.Normal, fwd ) > -0.4f )
		{
			Dbg( "стена под слишком острым углом, повернись к ней лицом" );
			return ClimbProbe.None;
		}

		float wallDist = (wall.HitPosition - from).WithZ( 0 ).Length;
		bool isNear = wallDist <= near;

		// 2) верхняя грань уступа
		var probe = wall.HitPosition + fwd * 6f;
		var topStart = new Vector3( probe.x, probe.y, origin.z + MantleMaxHeight + 12f );
		var topEnd = new Vector3( probe.x, probe.y, origin.z + minH - 8f );
		var top = TraceRay( topStart, topEnd );
		if ( !top.Hit || top.StartedSolid || top.Normal.z < 0.7f )
		{
			Dbg( "верх уступа не найден: препятствие выше " + MantleMaxHeight.ToString( "F0" ) + " или над ним что-то мешает" );
			return ClimbProbe.None;
		}

		float ledgeZ = top.HitPosition.z;
		float height = ledgeZ - origin.z;
		if ( height < minH || height > MantleMaxHeight )
		{
			Dbg( "высота уступа " + height.ToString( "F0" ) + " вне диапазона " + minH.ToString( "F0" ) + "-" + MantleMaxHeight.ToString( "F0" ) );
			return ClimbProbe.None;
		}

		var topPos = new Vector3( probe.x, probe.y, ledgeZ );
		if ( !HasHeadroom( topPos ) )
		{
			Dbg( "над уступом нет места для игрока" );
			return ClimbProbe.None;
		}

		float startSpeed = cc.Velocity.WithZ( 0 ).Length;

		// 3) вольт: низкое препятствие и за ним есть куда приземлиться
		if ( height <= VaultMaxHeight )
		{
			for ( float d = 16f; d <= VaultMaxDepth; d += 8f )
			{
				var p = topPos + fwd * d;
				var g = TraceRay( p + up * 16f, p - up * 220f );
				if ( !g.Hit || g.StartedSolid ) continue;
				if ( g.HitPosition.z >= ledgeZ - 18f ) continue; // ещё идёт верх препятствия

				var p2 = p + fwd * (r * 0.6f);
				var g2 = TraceRay( p2 + up * 16f, p2 - up * 220f );
				if ( g2.Hit && !g2.StartedSolid && g2.HitPosition.z < ledgeZ - 18f )
					g = g2;

				if ( !HasHeadroom( g.HitPosition ) ) continue;

				if ( !isNear ) return ClimbProbe.TooFar;

				Dbg( "ВОЛТ: высота " + height.ToString( "F0" ) );
				StartVault( origin, wall.HitPosition, g.HitPosition + up * 1f, fwd, ledgeZ, startSpeed );
				return ClimbProbe.Started;
			}

			Dbg( "вольт невозможен (нет места приземления за препятствием), пробую залезть" );
		}

		// 4) перелазка: забираемся на уступ (на истощении сил подтянуться нет)
		if ( IsExhausted )
		{
			Dbg( "нет сил подтянуться (истощение)" );
			return ClimbProbe.None;
		}

		float[] offsets = { r + 8f, r * 0.5f + 4f };
		foreach ( var off in offsets )
		{
			var p = new Vector3( wall.HitPosition.x, wall.HitPosition.y, ledgeZ ) + fwd * off;
			var g = TraceRay( p + up * 20f, p - up * 24f );
			if ( !g.Hit || g.StartedSolid ) continue;
			if ( MathF.Abs( g.HitPosition.z - ledgeZ ) > 8f ) continue;
			if ( !HasHeadroom( g.HitPosition ) ) continue;

			if ( !isNear ) return ClimbProbe.TooFar;

			Dbg( "ПЕРЕЛАЗКА: высота " + height.ToString( "F0" ) );
			StartMantle( origin, wall.HitPosition, g.HitPosition + up * 1f, fwd, height );
			return ClimbProbe.Started;
		}

		Dbg( "на уступе некуда встать (слишком узкий)" );
		return ClimbProbe.None;
	}

	void BeginClimbCommon( ClimbState state, Vector3 fwd )
	{
		climb = state;
		climbT = 0f;
		climbDir = fwd;

		cc.Velocity = Vector3.Zero;
		isRunning = false;
		isFastRunning = false;
		jumpExtendPending = false;
		isSliding = false;
		slideRequested = false;
		diveRequested = false;
		fallSpeed = 0f; // иначе после хвата в падении будет "фантомный" удар при приземлении

		// Через препятствие лезем в полный рост (место на уступе уже проверено)
		crouchLatched = false;
		proneLatched = false;
		Stance = PlayerStance.Stand;
		cc.Height = StandHeight;
		eyeSmoothTime = 0.12f;
	}

	void StartVault( Vector3 start, Vector3 wallFace, Vector3 land, Vector3 fwd, float ledgeZ, float startSpeed )
	{
		BeginClimbCommon( ClimbState.Vault, fwd );

		cW0 = start;
		cW2 = land;

		// Дуга (квадратичная кривая Безье): по горизонтали идём ровно, по вертикали
		// поднимаем контрольную точку так, чтобы пройти над краем с запасом.
		float r = cc.Radius;
		float total = MathF.Max( Vector3.Dot( (land - start).WithZ( 0 ), fwd ), 24f );
		float wallS = Vector3.Dot( (wallFace - start).WithZ( 0 ), fwd );

		float a = MathX.Clamp( (wallS - r * 0.8f) / total, 0.12f, 0.7f );
		float b = MathX.Clamp( (total - r * 0.9f) / total, a + 0.08f, 0.9f );
		float need = ledgeZ + VaultClearance;

		float zc = float.MinValue;
		float[] checks = { a, (a + b) * 0.5f, b };
		foreach ( var tt in checks )
		{
			float u = 1f - tt;
			float req = (need - u * u * start.z - tt * tt * land.z) / (2f * u * tt);
			zc = MathF.Max( zc, req );
		}

		cPc = new Vector3( (start.x + land.x) * 0.5f, (start.y + land.y) * 0.5f, zc );

		// Чем быстрее бежим, тем быстрее вольт
		float speedFactor = MathX.Clamp( startSpeed / RunSpeed, 0f, 1f );
		float lenFactor = MathX.Clamp( total / 90f, 0.85f, 1.4f );
		climbDuration = VaultDuration * lenFactor * MathX.Lerp( 1.2f, 0.85f, speedFactor );
		climbExitSpeed = MathX.Clamp( MathF.Max( startSpeed * 0.9f, WalkSpeed ), WalkSpeed, FastRunSpeed );

		// Рука-опора чередуется от вольта к вольту
		climbSide = -climbSide;

		landVelocity = -30f * LandingImpact; // толчок от препятствия
		SpendStamina( VaultStaminaCost );    // раньше этот код был недостижим и стамина за вольт не тратилась
		BroadcastMoveSound( (int)MoveSound.Jump, 0.8f );
	}

	void StartMantle( Vector3 start, Vector3 wallFace, Vector3 final, Vector3 fwd, float height )
	{
		BeginClimbCommon( ClimbState.Mantle, fwd );

		float r = cc.Radius;
		cW0 = start;
		cW1 = new Vector3( wallFace.x - fwd.x * (r + 2f), wallFace.y - fwd.y * (r + 2f), final.z );
		cW2 = final;

		float hFrac = MathX.Clamp( height / MantleMaxHeight, 0f, 1f );
		climbDuration = MantleDuration * MathX.Lerp( 0.7f, 1.1f, hFrac );

		// Невысокий толстый уступ: быстрый "шаг-подтяжка"
		if ( height <= VaultMaxHeight )
			climbDuration *= 0.65f;

		// Уставший лезет медленнее
		climbDuration *= MathX.Lerp( 1.25f, 1f, MathX.Clamp( Stamina / MathF.Max( MaxStamina, 1f ) * 2f, 0f, 1f ) );

		climbExitSpeed = 0f;

		pitchVelocity -= 8f * LandingPitchKick; // взгляд вверх на уступ
		SpendStamina( MantleStaminaCost );
		BroadcastMoveSound( (int)MoveSound.Stance, 0.9f );
	}

	static float SmoothStep01( float x )
	{
		x = MathX.Clamp( x, 0f, 1f );
		return x * x * (3f - 2f * x);
	}

	void UpdateClimb( float dt )
	{
		climbT += dt / MathF.Max( climbDuration, 0.05f );
		float t = MathX.Clamp( climbT, 0f, 1f );
		float intensity = ClimbCameraIntensity;

		Vector3 pos;

		if ( climb == ClimbState.Vault )
		{
			// Лёгкое сглаживание начала и конца: не рывок, а плавный разгон и приземление
			float te = MathX.Lerp( t, SmoothStep01( t ), 0.5f );
			float u = 1f - te;
			pos = cW0 * (u * u) + cPc * (2f * u * te) + cW2 * (te * te);

			// Камера: голова ныряет вперёд-вниз, корпус кренится на сторону опорной руки
			float s = MathF.Sin( MathF.PI * t );
			climbCamPosT = new Vector3( 0f, 3f * s, -7f * s ) * intensity;
			climbCamRotT = new Vector3( 6f * s, climbSide * 2f * MathF.Sin( MathF.PI * 2f * t ), climbSide * 5f * s ) * intensity;
			climbFovT = 6f * s * intensity;
		}
		else
		{
			// Подъём идёт в диапазоне 0.0..0.72, а вынос тела вперёд начинается уже на 0.35 —
			// исчезает "остановка лифта" на краю уступа
			float zK = SmoothStep01( t / 0.72f );
			float approachK = SmoothStep01( t / 0.40f );
			float forwardK = SmoothStep01( (t - 0.35f) / 0.65f );

			var xyStart = Vector3.Lerp( cW0, cW1, approachK );
			var xyFinal = Vector3.Lerp( xyStart, cW2, forwardK );
			pos = new Vector3( xyFinal.x, xyFinal.y, MathX.Lerp( cW0.z, cW2.z, zK ) );

			// Камера: мягкий взгляд на край -> усилие -> плавный выдох на уступ
			float reachW = MathF.Sin( MathX.Clamp( t / 0.45f, 0f, 1f ) * MathF.PI );
			float pullW = MathF.Sin( MathX.Clamp( (t - 0.25f) / 0.70f, 0f, 1f ) * MathF.PI );
			float sway = MathF.Sin( t * MathF.PI * 2f ) * pullW;

			climbCamPosT = new Vector3( sway * 0.9f, 2f * reachW + 3.5f * pullW, -3.5f * pullW ) * intensity;
			climbCamRotT = new Vector3( -8f * reachW + 5.5f * pullW, sway * 1.2f, sway * 2.4f ) * intensity;
			climbFovT = 3f * (reachW * 0.5f + pullW) * intensity;
		}

		WorldPosition = pos;
		cc.Velocity = Vector3.Zero;

		if ( climbT >= 1f )
			FinishClimb();
	}

	void FinishClimb()
	{
		bool wasVault = climb == ClimbState.Vault;

		WorldPosition = cW2;
		cc.Velocity = wasVault ? climbDir * climbExitSpeed : Vector3.Zero;

		// Приземление после вольта лёгкое, после подтяжки тяжелее (выдох и вес тела)
		landVelocity = (wasVault ? -40f : -70f) * LandingImpact;
		pitchVelocity = (wasVault ? 10f : 18f) * LandingPitchKick;
		BroadcastMoveSound( (int)MoveSound.Land, wasVault ? 0.6f : 0.8f );

		climb = ClimbState.None;
		sinceClimbEnd = 0;
		wasOnGround = true;
		fallSpeed = 0f;
		eyeSmoothTime = CrouchSmoothTime;

		climbCamPosT = Vector3.Zero;
		climbCamRotT = Vector3.Zero;
		climbFovT = 0f;
	}
}
