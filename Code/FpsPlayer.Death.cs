using System;
using System.Collections.Generic;
using Sandbox;

/// <summary>Состояние жизни игрока.</summary>
public enum LifeState
{
	/// <summary>Жив.</summary>
	Alive = 0,

	/// <summary>Здоровье на нуле: лежит, пульс угасает. Можно поднять или возродиться (удержание прыжка).</summary>
	Down = 1,

	/// <summary>Подтвердил возрождение: экран темнеет, игрок переносится на точку появления.</summary>
	Respawning = 2
}

/// <summary>
/// Смерть, пульс, возрождение и поднятие раненого.
///
/// Порядок: ХП = 0 → Down (рэгдолл, камера падает, пульс на мониторе угасает и обрывается писком) →
///   либо другой игрок поднимает (удержание F на теле) → Alive с ReviveHealth,
///   либо удержание прыжка RespawnHoldTime секунд → Respawning (затемнение) → точка появления → Alive.
///
/// Пульс считается всегда: живым он учащается от усталости и ранений (эффекты экрана, стук сердца).
/// </summary>
public sealed partial class FpsPlayer
{
	// ================= Смерть и возрождение =================
	[Property, Group( "Death" )] public bool AllowRevive { get; set; } = true;
	[Property, Group( "Death" ), Range( 1f, 10f )] public float ReviveHoldTime { get; set; } = 4f;
	[Property, Group( "Death" )] public float ReviveHealth { get; set; } = 30f;

	/// <summary>Сколько секунд держать прыжок, чтобы подтвердить возрождение.</summary>
	[Property, Group( "Death" ), Range( 1f, 10f )] public float RespawnHoldTime { get; set; } = 5.5f;

	/// <summary>Через сколько секунд после падения можно начать возрождение (защита от случайного удержания прыжка).</summary>
	[Property, Group( "Death" )] public float RespawnMinDelay { get; set; } = 1.2f;

	/// <summary>Сколько секунд угасает пульс до остановки сердца.</summary>
	[Property, Group( "Death" ), Range( 1f, 10f )] public float DyingDuration { get; set; } = 3.6f;

	/// <summary>Время затемнения экрана при возрождении.</summary>
	[Property, Group( "Death" ), Range( 0.2f, 3f )] public float RespawnFadeTime { get; set; } = 0.8f;

	[Property, Group( "Death" )] public bool UseRagdoll { get; set; } = true;

	/// <summary>Писк монитора и стук сердца (генерируются кодом, файлы не нужны).</summary>
	[Property, Group( "Death" )] public bool HeartSounds { get; set; } = true;
	[Property, Group( "Death" ), Range( 0f, 1f )] public float HeartSoundVolume { get; set; } = 0.6f;

	// ================= Восстановление здоровья (выкл. по умолчанию, для серверных правил) =================
	[Property, Group( "Vitals" )] public float HealthRegenRate { get; set; } = 0f;
	[Property, Group( "Vitals" )] public float HealthRegenDelay { get; set; } = 6f;

	// =====================================================================
	[Sync] public LifeState Life { get; private set; }

	public bool IsDead => Life != LifeState.Alive;
	public bool IsDowned => Life == LifeState.Down;

	/// <summary>Сколько секунд игрок лежит (0, если жив).</summary>
	public float TimeDown => Life == LifeState.Alive ? 0f : (float)sinceDown;

	/// <summary>Сердце остановилось.</summary>
	public bool IsFlatlined => Life != LifeState.Alive && sinceDown >= DyingDuration;

	/// <summary>Пульс, уд/мин (0 после остановки).</summary>
	public float HeartRate { get; private set; } = 72f;

	/// <summary>Счётчик сердечных циклов (непрерывный, для рисования ЭКГ).</summary>
	public float HeartCycles { get; private set; }

	/// <summary>Сила сигнала ЭКГ 0..1.</summary>
	public float HeartAmplitude { get; private set; } = 1f;

	/// <summary>Импульс удара сердца 0..1 (резко растёт на ударе и гаснет): для пульсации виньетки.</summary>
	public float HeartbeatPulse { get; private set; }

	/// <summary>Прогресс подтверждения возрождения 0..1.</summary>
	public float RespawnProgress { get; private set; }

	/// <summary>Затемнение экрана 0..1 (возрождение).</summary>
	public float ScreenFade { get; private set; }

	/// <summary>Свежий урон 0..1 (вспышка по краям экрана).</summary>
	public float DamageFlash { get; private set; }

	/// <summary>Кто последний раз поднял игрока (для надписи на экране).</summary>
	public string LastRevivedBy { get; private set; }
	public TimeSince SinceRevived { get; private set; } = 999f;
	public TimeSince SinceRespawned { get; private set; } = 999f;

	/// <summary>Индикаторы направления урона для HUD.</summary>
	public struct HitIndicator
	{
		/// <summary>Угол источника относительно взгляда, градусы (0 = спереди, 90 = справа).</summary>
		public float WorldYaw;
		public float Strength;
		public TimeSince Age;
	}

	public IReadOnlyList<HitIndicator> HitIndicators => hitIndicators;
	readonly List<HitIndicator> hitIndicators = new();

	public Action OnRespawned { get; set; }
	public Action<string> OnRevived { get; set; }

	TimeSince sinceDown = 999f;
	float deathRollSide = 1f;
	Transform initialSpawn;
	bool hasInitialSpawn;

	HeartAudio heartAudio;
	int lastBeatIndex;
	bool flatlineSounded;
	TimeSince sinceDamage = 999f;

	// эффекты экрана
	Vignette fxVignette;
	ColorAdjustments fxColor;
	ChromaticAberration fxChroma;
	float fxDown;

	// ---------------------------------------------------------------
	// Подготовка (OnStart)
	// ---------------------------------------------------------------
	void SetupLife()
	{
		initialSpawn = WorldTransform;
		hasInitialSpawn = true;

		// Действия других игроков с этим (поднять, осмотреть, представиться, оттолкнуть): FpsPlayer.Social.cs
		CreatePersonInteract();
	}

	/// <summary>Экран смерти и эффекты ранения: добавляем к HUD игрока, если в префабе его нет.</summary>
	void EnsureLifeOverlay()
	{
		if ( Components.Get<LifeOverlay>( FindMode.EverythingInSelfAndDescendants ) is not null ) return;

		var hud = Components.Get<PlayerHud>( FindMode.EverythingInSelfAndDescendants );
		if ( hud is null )
		{
			Log.Warning( "[FpsPlayer] Не найден PlayerHud: экран смерти не будет показан." );
			return;
		}

		// Локальный компонент: не должен уйти в снимок объекта для подключившихся позже
		var overlay = hud.GameObject.Components.Create<LifeOverlay>();
		overlay.Flags |= ComponentFlags.NotNetworked;
	}

	void EnsureWeaponHud()
	{
		if ( Components.Get<WeaponHud>( FindMode.EverythingInSelfAndDescendants ) is not null ) return;
		var hud = Components.Get<PlayerHud>( FindMode.EverythingInSelfAndDescendants );
		if ( hud is null ) return;
		var wh = hud.GameObject.Components.Create<WeaponHud>();
		wh.Flags |= ComponentFlags.NotNetworked;
	}

	/// <summary>Физика лежащего: только гравитация и трение (тело осталось там, где упало).</summary>
	void UpdateDeadPhysics( float dt )
	{
		var gravity = Scene.PhysicsWorld.Gravity * GravityScale;

		if ( cc.IsOnGround )
		{
			cc.Velocity = cc.Velocity.WithZ( 0 );
			cc.ApplyFriction( GroundFriction * 2f, 100f );
		}
		else
		{
			cc.Velocity += gravity * dt;
		}

		cc.Height = HeightFor( PlayerStance.Prone );
		cc.Move();

		isRunning = isFastRunning = false;
		WeaponReadiness = 0f;
		PublishNetState();
	}

	// ---------------------------------------------------------------
	// Урон и смерть (выполняется у владельца)
	// ---------------------------------------------------------------
	void Die()
	{
		if ( Life != LifeState.Alive ) return;

		Life = LifeState.Down;
		sinceDown = 0;
		RespawnProgress = 0f;
		flatlineSounded = false;
		deathRollSide = Random.Shared.Next( 0, 2 ) == 0 ? -1f : 1f;

		EndSlide();
		isDiving = false;
		isRunning = isFastRunning = false;
		fastRunLatched = false;
		slideRequested = diveRequested = false;
		if ( climb != ClimbState.None )
		{
			climb = ClimbState.None;
			climbCamPosT = climbCamRotT = Vector3.Zero;
			climbFovT = 0f;
		}

		// Падение: голова бьётся о землю
		landVelocity -= 90f;
		pitchVelocity += 40f;
		AddShake( 0.7f );

		BroadcastMoveSound( (int)MoveSound.Land, 1.2f );
		OnDied?.Invoke();
	}

	/// <summary>
	/// Поднять игрока. Вызывает хост после проверки действия "ПОДНЯТЬ" (FpsPlayer.Social.cs).
	/// byPlayerId = объект игрока, который помог (имя показывается так, как его знает поднятый).
	/// </summary>
	[Rpc.Owner]
	public void ReceiveRevive( Guid byPlayerId )
	{
		if ( !FromHost ) return;
		if ( Life != LifeState.Down || !AllowRevive ) return;

		var by = FindPlayer( Scene, byPlayerId );
		string who = by is not null ? by.NameFor( this ) : "СОЮЗНИК";

		Life = LifeState.Alive;
		Health = MathF.Min( MaxHealth, MathF.Max( 1f, ReviveHealth ) );
		RespawnProgress = 0f;
		LastRevivedBy = who;
		SinceRevived = 0;

		// Встаём с земли: сначала на колено (присед), дальше как обычно
		Stance = PlayerStance.Prone;
		proneLatched = false;
		crouchLatched = true;
		stanceBusyUntil = 0f;

		pitchVelocity -= 20f;
		landVelocity += 40f;

		Notify( "МЕД", "ВАС ПОДНЯЛ: " + who, NoticeKind.Good, 4f );
		OnRevived?.Invoke( who );
	}

	void BeginRespawn()
	{
		if ( Life != LifeState.Down ) return;
		Life = LifeState.Respawning;
		RespawnProgress = 1f;
	}

	void DoRespawn()
	{
		var spawn = GameNetworkManager.Current?.PickSpawnTransform()
			?? (hasInitialSpawn ? initialSpawn : WorldTransform);

		WorldPosition = spawn.Position;
		EyeAngles = new Angles( 0f, spawn.Rotation.Yaw(), 0f );
		WorldRotation = Rotation.FromYaw( EyeAngles.yaw );
		GameObject.Network.ClearInterpolation(); // без "перелёта" через карту у других игроков

		cc.Velocity = Vector3.Zero;
		Health = MaxHealth;
		Stamina = MaxStamina;
		IsExhausted = false;
		tacFuel = 1f;

		Stance = PlayerStance.Stand;
		crouchLatched = proneLatched = false;
		stanceBusyUntil = 0f;
		isSliding = isDiving = false;
		fallSpeed = 0f;
		wasOnGround = true;
		WeaponReadiness = 1f;

		// Камера: сразу в нормальное положение (экран ещё чёрный)
		smoothZ = WorldPosition.z;
		currentEyeHeight = EyeHeight;
		landOffset = landVelocity = pitchOffset = pitchVelocity = 0f;
		roll = 0f;
		trauma = 0f;
		deathCamBlend = 0f;

		hitIndicators.Clear();
		DamageFlash = 0f;
		RespawnProgress = 0f;
		ResetSpawnSafety();
		Life = LifeState.Alive;
		SinceRespawned = 0;
		HandsUp = false;
		ResetWeaponsAfterRespawn();
		HostOnRespawned(); // стяжки и конвой снимает хост

		OnRespawned?.Invoke();
	}

	// ---------------------------------------------------------------
	// Защита при появлении
	// ---------------------------------------------------------------

	/// <summary>
	/// Сколько секунд после появления игрок может висеть на месте, ожидая пол под ногами.
	/// У подключившегося клиента коллизия карты может появиться на несколько кадров позже игрока.
	/// </summary>
	[Property, Group( "Spawn" ), Range( 0f, 15f )] public float SpawnSettleTimeout { get; set; } = 6f;

	/// <summary>Упал ниже этой высоты (провалился сквозь карту) = перенос на точку появления.</summary>
	[Property, Group( "Spawn" )] public float KillZ { get; set; } = -8000f;

	bool spawnSettled;
	TimeSince sinceSpawnStart;

	void ResetSpawnSafety()
	{
		spawnSettled = false;
		sinceSpawnStart = 0;
	}

	/// <summary>true = физику в этом тике не считаем (ждём пол или только что вернули на точку).</summary>
	bool UpdateSpawnSafety()
	{
		if ( WorldPosition.z < KillZ )
		{
			Log.Warning( $"[FpsPlayer] Провалился под карту ({WorldPosition}), возвращаю на точку появления." );
			DoRespawn();
			return true;
		}

		if ( spawnSettled ) return false;

		var from = WorldPosition + Vector3.Up * 16f;
		var tr = TraceRay( from, from + Vector3.Down * 2048f );

		if ( tr.Hit || sinceSpawnStart > SpawnSettleTimeout )
		{
			spawnSettled = true;
			if ( !tr.Hit )
				Log.Warning( "[FpsPlayer] Под точкой появления нет пола: проверь SpawnPoint и коллизию карты." );
			return false;
		}

		// Пола ещё нет: висим, не набирая скорость падения
		cc.Velocity = Vector3.Zero;
		PublishNetState();
		return true;
	}

	// ---------------------------------------------------------------
	// Каждый кадр у владельца
	// ---------------------------------------------------------------
	void UpdateLife( float dt )
	{
		UpdateHeart( dt );

		if ( Life == LifeState.Down )
		{
			bool holding = !LockInput && sinceDown >= RespawnMinDelay && Input.Down( "Jump" );
			RespawnProgress = holding
				? MathF.Min( 1f, RespawnProgress + dt / MathF.Max( RespawnHoldTime, 0.1f ) )
				: MathF.Max( 0f, RespawnProgress - dt * 1.5f );

			if ( RespawnProgress >= 1f )
				BeginRespawn();
		}
		else if ( Life == LifeState.Respawning )
		{
			ScreenFade = MathF.Min( 1f, ScreenFade + dt / MathF.Max( RespawnFadeTime, 0.05f ) );
			if ( ScreenFade >= 1f )
				DoRespawn();
		}
		else
		{
			// После возрождения экран светлеет медленнее, чем темнел
			ScreenFade = MathF.Max( 0f, ScreenFade - dt / MathF.Max( RespawnFadeTime * 1.4f, 0.05f ) );

			if ( HealthRegenRate > 0f && sinceDamage > HealthRegenDelay && Health < MaxHealth )
				Health = MathF.Min( MaxHealth, Health + HealthRegenRate * dt );
		}

		DamageFlash = MathF.Max( 0f, DamageFlash - dt * 1.6f );
		hitIndicators.RemoveAll( h => h.Age > 1.6f );

		UpdateScreenEffects( dt );
	}

	/// <summary>Модель сердца: темп, сила сигнала, удары. Звук: писк монитора у лежащего, стук сердца у раненого.</summary>
	void UpdateHeart( float dt )
	{
		float hpFrac = MathX.Clamp( Health / MathF.Max( MaxHealth, 1f ), 0f, 1f );
		float lowHp = MathX.Clamp( (0.4f - hpFrac) / 0.4f, 0f, 1f );

		float targetRate, amp;
		if ( Life == LifeState.Alive )
		{
			float effort = 1f - MathX.Clamp( Stamina / MathF.Max( MaxStamina, 1f ), 0f, 1f );
			targetRate = 70f + effort * 55f + lowHp * 45f + (isFastRunning ? 20f : 0f);
			amp = 1f;
		}
		else
		{
			// Угасание: сначала частит (шок), затем замедляется и слабеет
			float k = MathX.Clamp( sinceDown / MathF.Max( DyingDuration, 0.1f ), 0f, 1f );
			targetRate = k >= 1f ? 0f : MathX.Lerp( 145f, 32f, MathF.Pow( k, 0.75f ) );
			amp = k >= 1f ? 0f : MathX.Lerp( 1f, 0.35f, k );
		}

		HeartRate = Life == LifeState.Alive ? MathX.Lerp( HeartRate, targetRate, MathF.Min( dt * 0.8f, 1f ) ) : targetRate;
		HeartAmplitude = amp;
		HeartCycles += HeartRate / 60f * dt;
		HeartbeatPulse = MathF.Max( 0f, HeartbeatPulse - dt * 3.5f );

		// Удар = пик R (0.23 цикла)
		int beat = (int)MathF.Floor( HeartCycles - 0.23f );
		if ( beat != lastBeatIndex )
		{
			lastBeatIndex = beat;
			if ( HeartRate > 1f )
			{
				HeartbeatPulse = 1f;

				if ( Life == LifeState.Down )
					Audio?.Beep( 0.35f + 0.65f * amp );
				else if ( Life == LifeState.Alive && lowHp > 0.05f )
				{
					Audio?.Thump( lowHp );
					pitchVelocity += 1.6f * lowHp * CameraMotion; // удар сердца отдаётся в голову
				}
			}
		}

		if ( IsFlatlined && !flatlineSounded )
		{
			flatlineSounded = true;
			Audio?.Flatline( 3.2f );
		}

		heartAudio?.Update();
	}

	HeartAudio Audio
	{
		get
		{
			if ( !HeartSounds || IsProxy ) return null;
			heartAudio ??= new HeartAudio();
			heartAudio.Volume = HeartSoundVolume;
			return heartAudio;
		}
	}

	void UpdateScreenEffects( float dt )
	{
		var cam = Scene.Camera;
		if ( cam is null ) return;

		float hpFrac = MathX.Clamp( Health / MathF.Max( MaxHealth, 1f ), 0f, 1f );
		float lowHp = Life == LifeState.Alive ? MathX.Clamp( (0.4f - hpFrac) / 0.4f, 0f, 1f ) : 0f;
		float flat = IsFlatlined ? MathX.Clamp( (sinceDown - DyingDuration) / 1.5f, 0f, 1f ) : 0f;
		fxDown = MathX.Lerp( fxDown, Life != LifeState.Alive ? 1f : 0f, MathF.Min( dt * 3f, 1f ) );

		float vignette = lowHp * 0.35f + DamageFlash * 0.35f + HeartbeatPulse * MathF.Max( lowHp, fxDown * (1f - flat) ) * 0.18f + fxDown * 0.45f;
		float saturation = 1f - MathF.Max( lowHp * 0.55f, fxDown * MathX.Lerp( 0.6f, 0.92f, flat ) );
		float chroma = DamageFlash * 0.7f + fxDown * 0.35f * (1f - flat);

		// Компоненты создаём, только когда эффект впервые понадобился (и не трогаем камеру у здоровых)
		bool needed = vignette > 0.001f || saturation < 0.999f || chroma > 0.001f;
		if ( needed && fxVignette is null )
		{
			fxVignette = cam.GameObject.Components.GetOrCreate<Vignette>();
			fxColor = cam.GameObject.Components.GetOrCreate<ColorAdjustments>();
			fxChroma = cam.GameObject.Components.GetOrCreate<ChromaticAberration>();
			fxVignette.Flags |= ComponentFlags.NotNetworked;
			fxColor.Flags |= ComponentFlags.NotNetworked;
			fxChroma.Flags |= ComponentFlags.NotNetworked;
			fxColor.Brightness = 1f;
			fxColor.Contrast = 1f;
		}

		if ( fxVignette is null ) return;

		fxVignette.Color = new Color( 0.32f, 0.02f, 0.02f, 1f );
		fxVignette.Intensity = MathX.Clamp( vignette, 0f, 1f );
		fxColor.Saturation = MathX.Clamp( saturation, 0f, 1f );
		fxColor.Brightness = 1f - 0.3f * flat;
		fxChroma.Scale = MathX.Clamp( chroma, 0f, 1f );
	}

	protected override void OnDestroy()
	{
		heartAudio?.Dispose();
		heartAudio = null;
	}
}

/// <summary>
/// Процедурный звук: писк кардиомонитора, длинный писк остановки сердца и глухой стук сердца.
/// Генерируется в SoundStream, звуковые файлы не нужны. Только для локального игрока.
/// </summary>
sealed class HeartAudio : IDisposable
{
	const int Rate = 44100;
	const float BeepHz = 960f;
	const float BeepLen = 0.11f;
	const float ThumpLen = 0.16f;

	SoundStream stream;
	SoundHandle handle;
	double clock;
	readonly List<(double start, float gain)> beeps = new();
	readonly List<(double start, float gain)> thumps = new();
	double flatStart = -1, flatEnd = -1;
	readonly short[] chunk = new short[512];

	public float Volume { get; set; } = 0.6f;

	// Небольшая задержка, чтобы новый звук попадал в ещё не записанный буфер
	double Now => clock + 0.02;

	public void Beep( float gain ) => beeps.Add( (Now, gain) );
	public void Thump( float gain ) => thumps.Add( (Now, gain) );

	public void Flatline( float seconds )
	{
		flatStart = Now;
		flatEnd = Now + seconds;
	}

	public void Update()
	{
		bool busy = beeps.Count > 0 || thumps.Count > 0 || clock < flatEnd;
		if ( !busy && stream is null ) return;

		if ( stream is null )
		{
			stream = new SoundStream( Rate, 1 );
			handle = stream.Play( 1f, 1f );
			if ( handle.IsValid() ) handle.ListenLocal = true;
		}

		// Держим в очереди ~70 мс звука
		int guard = 0;
		while ( stream.QueuedSampleCount < Rate * 0.07f && guard++ < 16 )
		{
			for ( int i = 0; i < chunk.Length; i++ )
			{
				double t = clock + i / (double)Rate;
				float v = 0f;

				foreach ( var (s, g) in beeps )
				{
					double x = t - s;
					if ( x < 0 || x > BeepLen ) continue;
					float env = MathF.Min( 1f, (float)x / 0.004f ) * MathF.Min( 1f, (float)(BeepLen - x) / 0.012f );
					v += MathF.Sin( (float)(2.0 * Math.PI * BeepHz * t) ) * 0.32f * env * g;
				}

				foreach ( var (s, g) in thumps )
				{
					double x = t - s;
					if ( x < 0 || x > ThumpLen ) continue;
					// "лаб-даб": два глухих удара
					float e1 = MathF.Exp( -(float)x * 38f );
					float e2 = x > 0.07 ? MathF.Exp( -(float)(x - 0.07) * 45f ) * 0.6f : 0f;
					v += MathF.Sin( (float)(2.0 * Math.PI * 52.0 * t) ) * 0.55f * (e1 + e2) * g;
				}

				if ( t >= flatStart && t <= flatEnd )
				{
					float fadeIn = MathF.Min( 1f, (float)(t - flatStart) / 0.01f );
					float fadeOut = MathF.Min( 1f, (float)(flatEnd - t) / 1.2f );
					v += MathF.Sin( (float)(2.0 * Math.PI * BeepHz * t) ) * 0.28f * fadeIn * fadeOut;
				}

				v *= Volume;
				chunk[i] = (short)(MathX.Clamp( v, -1f, 1f ) * short.MaxValue);
			}

			stream.WriteData( chunk );
			clock += chunk.Length / (double)Rate;
		}

		beeps.RemoveAll( b => clock > b.start + BeepLen + 0.05 );
		thumps.RemoveAll( b => clock > b.start + ThumpLen + 0.05 );
	}

	public void Dispose()
	{
		stream?.Close();
		stream = null;
	}
}
