#pragma warning disable CS0618 // CitizenAnimationHelper / Body.Set используют AnimGraph1

using System;
using Sandbox;
using Sandbox.Citizen;

/// <summary>
/// Модель игрока, анимация и звуки движения, видимые/слышимые ВСЕМ игрокам.
///
/// Сеть: владелец пишет компактное состояние ([Sync] NetMoveFlags, NetLean, Stance, EyeAngles).
/// Остальные клиенты (IsProxy) по нему анимируют модель и сами считают шаги по реальному движению,
/// поэтому шаги не гоняются по сети пакетами, а слышны у всех.
/// Разовые события (прыжок, приземление, слайд, смена стойки) идут через Rpc.Broadcast.
/// </summary>
public sealed partial class FpsPlayer
{
	[Flags]
	public enum NetMove
	{
		None = 0,
		Grounded = 1 << 0,
		Running = 1 << 1,
		FastRunning = 1 << 2,
		Sliding = 1 << 3,
		Diving = 1 << 4,
		Climbing = 1 << 5,
		SlowWalk = 1 << 6
	}

	public enum MoveSound
	{
		Jump,
		Land,
		Slide,
		Stance
	}

	[Sync] public NetMove NetMoveFlags { get; private set; }
	[Sync] public float NetLean { get; private set; }

	bool NetHas( NetMove f ) => (NetMoveFlags & f) != 0;

	CitizenAnimationHelper anim;
	float duckLevel;

	// у чужих игроков
	Vector3 proxyLastPos;
	Vector3 proxyVel;
	float proxyStride;
	int proxyLastStep = -1;

	void CreateBody()
	{
		var go = new GameObject( true, "Body" );
		go.Parent = GameObject;
		go.LocalPosition = Vector3.Zero;
		go.LocalRotation = Rotation.Identity;
		go.NetworkMode = NetworkMode.Never; // тело создаётся на каждой машине локально

		Body = go.Components.Create<SkinnedModelRenderer>();
		Body.Model = BodyModel ?? Model.Load( "models/citizen/citizen.vmdl" );

		if ( UseCitizenAnimation )
		{
			anim = go.Components.Create<CitizenAnimationHelper>();
			anim.Target = Body;
		}

		UpdateBodyVisibility();
	}

	ModelPhysics ragdoll;

	/// <summary>Рэгдолл у лежащего игрока (на каждой машине локально, по синхронизированному Life).</summary>
	void UpdateRagdoll()
	{
		if ( !Body.IsValid() ) return;

		bool want = UseRagdoll && Life != LifeState.Alive;

		if ( want && ragdoll is null )
		{
			if ( anim is not null ) anim.Enabled = false;

			ragdoll = Body.GameObject.Components.Create<ModelPhysics>();
			ragdoll.Model = Body.Model;
			ragdoll.Renderer = Body;
			ragdoll.MotionEnabled = true;
		}
		else if ( !want && ragdoll is not null )
		{
			ragdoll.Destroy();
			ragdoll = null;

			Body.GameObject.LocalPosition = Vector3.Zero;
			Body.GameObject.LocalRotation = Rotation.Identity;
			if ( anim is not null ) anim.Enabled = true;
		}
	}

	/// <summary>Своё тело скрыто от своей камеры (только тень). Чужие тела видны всегда.</summary>
	void UpdateBodyVisibility()
	{
		if ( !Body.IsValid() ) return;

		var want = (HideBodyFromCamera && !IsProxy)
			? ModelRenderer.ShadowRenderType.ShadowsOnly
			: ModelRenderer.ShadowRenderType.On;

		if ( Body.RenderType != want )
			Body.RenderType = want;
	}

	void PublishNetState()
	{
		var f = NetMove.None;
		if ( cc.IsOnGround ) f |= NetMove.Grounded;
		if ( isRunning ) f |= NetMove.Running;
		if ( isFastRunning ) f |= NetMove.FastRunning;
		if ( isSliding ) f |= NetMove.Sliding;
		if ( isDiving ) f |= NetMove.Diving;
		if ( climb != ClimbState.None ) f |= NetMove.Climbing;
		if ( isSlowWalking ) f |= NetMove.SlowWalk;

		if ( NetMoveFlags != f ) NetMoveFlags = f;

		// Округляем, чтобы не слать по сети каждое микроизменение
		float lean = MathF.Round( sideLean * 20f ) / 20f;
		if ( MathF.Abs( NetLean - lean ) > 0.001f ) NetLean = lean;
	}

	// ---------------------------------------------------------------
	// Чужой игрок: анимация и шаги по наблюдаемому движению
	// ---------------------------------------------------------------
	void UpdateProxy()
	{
		float dt = MathF.Max( Time.Delta, 0.0001f );

		var pos = WorldPosition;
		var v = (pos - proxyLastPos) / dt;
		proxyLastPos = pos;

		// Телепорт / респаун: не превращаем в бешеную скорость
		if ( v.Length > 2500f ) v = Vector3.Zero;

		float k = 1f - MathF.Exp( -dt / 0.08f );
		proxyVel = Vector3.Lerp( proxyVel, v, k );

		bool grounded = NetHas( NetMove.Grounded ) && !NetHas( NetMove.Climbing );
		float h = proxyVel.WithZ( 0 ).Length;
		bool walking = grounded && !NetHas( NetMove.Sliding ) && !NetHas( NetMove.Diving )
			&& h > (Stance == PlayerStance.Prone ? 6f : 20f);

		if ( walking )
		{
			proxyStride += StrideRate( h, Stance ) * dt;
			int step = (int)MathF.Floor( proxyStride / MathF.PI );
			if ( step != proxyLastStep )
			{
				proxyLastStep = step;
				PlayFootstep( step & 1, MathX.Clamp( h / RunSpeed, 0f, 1.5f ), Stance, NetHas( NetMove.SlowWalk ) );
			}
		}

		UpdateBodyAnimation( proxyVel, proxyVel.WithZ( 0 ), grounded );
	}

	// ---------------------------------------------------------------
	// Анимация модели (Citizen, AnimGraph1)
	// ---------------------------------------------------------------
	void UpdateBodyAnimation( Vector3 velocity, Vector3 wish, bool grounded )
	{
		UpdateHandPose();
		UpdateWeaponBodyAnim();
		if ( anim is null || ragdoll is not null ) return;

		// У Citizen нет анимации лёжа: пока показываем глубокий присед.
		// Для своей модели с позой prone подключи параметр анимграфа здесь (см. ROADMAP).
		float duckTarget = Stance == PlayerStance.Stand ? 0f : 1f;
		if ( IsSliding || IsDiving ) duckTarget = 1f;
		duckLevel = MathX.Lerp( duckLevel, duckTarget, MathX.Clamp( Time.Delta * 10f, 0f, 1f ) );

		anim.WithVelocity( velocity );
		anim.WithWishVelocity( wish );
		anim.IsGrounded = grounded;
		anim.DuckLevel = duckLevel;
		anim.WithLook( EyeAngles.Forward, 1f, 0.5f, 0.5f );
		anim.MoveStyle = (IsRunning || IsFastRunning)
			? CitizenAnimationHelper.MoveStyles.Run
			: CitizenAnimationHelper.MoveStyles.Walk;
	}

	// ---------------------------------------------------------------
	// Звуки
	// ---------------------------------------------------------------
	SoundEvent SurfaceStep( int foot, out Vector3 pos )
	{
		pos = WorldPosition;
		SoundEvent ev = FootstepSound;

		if ( SurfaceFootsteps )
		{
			var tr = TraceRay( WorldPosition + Vector3.Up * 8f, WorldPosition - Vector3.Up * 16f );
			if ( tr.Hit && tr.Surface is not null )
			{
				var fromSurface = foot == 0 ? tr.Surface.SoundCollection.FootLeft : tr.Surface.SoundCollection.FootRight;
				if ( fromSurface is not null ) ev = fromSurface;
				pos = tr.HitPosition + tr.Normal * 5f;
			}
		}

		return ev;
	}

	void PlayFootstep( int foot, float speedRatio, PlayerStance stance, bool slowWalk )
	{
		var ev = SurfaceStep( foot, out var pos );
		if ( ev is null ) return;

		float volume = stance switch
		{
			PlayerStance.Prone => 0.18f,
			PlayerStance.Crouch => slowWalk ? 0.2f : 0.35f,
			_ => slowWalk ? 0.25f : MathX.Lerp( 0.55f, 1.15f, MathX.Clamp( speedRatio, 0f, 1f ) )
		};

		var handle = Sound.Play( ev, pos );
		if ( !handle.IsValid() ) return;

		handle.Volume *= volume * FootstepVolume;
		if ( stance == PlayerStance.Prone ) handle.Pitch *= 0.8f; // глухой шорох, а не шаг
	}

	/// <summary>Разовые звуки движения: слышат все игроки (на владельце тоже вызывается).</summary>
	[Rpc.Broadcast( NetFlags.Unreliable )]
	void BroadcastMoveSound( int kind, float strength )
	{
		var type = (MoveSound)kind;

		SoundEvent ev = type switch
		{
			MoveSound.Jump => JumpSound,
			MoveSound.Land => LandSound,
			MoveSound.Slide => SlideSound,
			MoveSound.Stance => StanceSound,
			_ => null
		};

		var pos = WorldPosition;

		// Нет своего звука: берём звук поверхности (шорох / удар ногами)
		if ( ev is null && type != MoveSound.Slide )
			ev = SurfaceStep( 0, out pos );

		if ( ev is null ) return;

		var handle = Sound.Play( ev, pos );
		if ( handle.IsValid() )
			handle.Volume *= MathX.Clamp( strength, 0f, 2f );

		if ( type == MoveSound.Jump || type == MoveSound.Land )
			Body?.Set( "b_jump", true );
	}
}
