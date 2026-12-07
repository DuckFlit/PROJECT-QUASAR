using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Citizen;
using Sandbox.Utility;

/// <summary>
/// Оружие игрока. Создаётся на каждой машине локально (объект не сетевой) по снаряжению игрока:
///  - у владельца: логика (задачи, магазин, огонь, прицел), модель от первого лица;
///  - у всех: модель в руке тела, эффекты выстрела по сетевому событию от владельца.
/// Сетевое состояние, которое видят другие (какое оружие в руках, целится ли), лежит на FpsPlayer.
///
/// Логика — порт MW Base (Garry's Mod): система задач, конус разброса (бедро → прицел, рост за выстрел),
/// отдача диапазонами с ростом в очереди и снижением в прицеле, тактическая/пустая перезарядка.
/// Попадание и урон — стадия 2 (решает хост).
/// </summary>
public sealed class Weapon : Component
{
	public WeaponResource Data { get; private set; }
	public FpsPlayer Holder { get; private set; }
	public int Index { get; private set; }

	// ================= Состояние (у владельца) =================
	public int Clip { get; private set; }
	public int Reserve { get; private set; }
	public FireModes FireMode { get; private set; } = FireModes.Semi;

	/// <summary>Оружие в руках (достаётся, готово или убирается).</summary>
	public bool IsOut { get; private set; }

	/// <summary>0..1 — выход в прицел.</summary>
	public float AimDelta { get; private set; }
	public bool IsAiming => AimDelta > 0.5f;

	/// <summary>Текущий конус разброса, градусы.</summary>
	public float Cone => MathX.Lerp( Data.ConeHip, Data.ConeAds, AimDelta ) + coneAdd;

	public WeaponTask CurrentTask => current;
	public bool IsReloading => current is ReloadTask;
	public float TaskProgress => current is ReloadTask r && r.Duration > 0f ? MathX.Clamp( r.Elapsed / r.Duration, 0f, 1f ) : 0f;

	/// <summary>Спуск зажат (выставляет игрок каждый кадр).</summary>
	public bool TriggerHeld { get; set; }

	public float TimeUntilNextShot => nextShotTime - Time.Now;

	/// <summary>Можно стрелять прямо сейчас (не считая темпа).</summary>
	public bool CanShootNow => IsOut && Holder is not null && Holder.CanUseWeapon && !Holder.BlockWeapon
		&& current is not DeployTask and not HolsterTask && !rechamberPending;

	WeaponTask current;
	readonly DeployTask taskDeploy = new();
	readonly HolsterTask taskHolster = new();
	readonly FireTask taskFire = new();
	readonly ReloadTask taskReload = new();
	readonly FireModeTask taskFireMode = new();
	readonly RechamberTask taskRechamber = new();

	float nextShotTime;
	TimeSince sinceLastShot = 999f;
	int sprayRounds;
	float coneAdd;
	bool rechamberPending;

	// ================= Модели =================
	GameObject viewRoot;
	SkinnedModelRenderer viewRenderer;
	SkinnedModelRenderer armsRenderer;
	BaseWeaponModel viewFx;

	GameObject worldRoot;
	SkinnedModelRenderer worldRenderer;
	BaseWeaponModel worldFx;

	// Движение модели от первого лица
	Vector3 kickPos;
	Vector3 kickVel;
	Angles kickAng;
	Angles kickAngVel;
	Angles swayAng;
	Angles lastEye;
	float bobPhase;
	float drawBlend; // 0 = убрано вниз, 1 = в руках

	const string MuzzlePrefab = "prefabs/effects/default_muzzleflash.prefab";
	const string TracerPrefab = "prefabs/effects/default_tracer.prefab";

	// =====================================================================
	//  Создание
	// =====================================================================
	public void Setup( FpsPlayer holder, WeaponResource data, int index )
	{
		Holder = holder;
		Data = data;
		Index = index;

		Clip = data.ClipSize;
		Reserve = data.StartReserve;
		FireMode = BestFireMode( data.FireModes );
	}

	static FireModes BestFireMode( FireModes modes )
	{
		if ( modes.HasFlag( FireModes.Auto ) ) return FireModes.Auto;
		if ( modes.HasFlag( FireModes.Burst ) ) return FireModes.Burst;
		return FireModes.Semi;
	}

	/// <summary>Достать (у всех: модель в руке; у владельца ещё и от первого лица и задача Deploy).</summary>
	public void Equip( bool local )
	{
		IsOut = true;
		CreateWorldModel( local );

		if ( local )
		{
			CreateViewModel();
			current = null;
			ForceTask( taskDeploy );
		}
	}

	/// <summary>Убрать мгновенно (смерть, смена без анимации, отключение).</summary>
	public void ForceUnequip()
	{
		current?.OnInterrupted( this );
		current = null;
		IsOut = false;
		AimDelta = 0f;
		TriggerHeld = false;
		DestroyModels();
	}

	/// <summary>Начать убирать (у владельца). По окончании игрок достаёт следующее оружие.</summary>
	public bool BeginHolster()
	{
		if ( !IsOut ) return false;
		if ( current is HolsterTask ) return true;
		ForceTask( taskHolster );
		return true;
	}

	public bool IsHolstering => current is HolsterTask;

	protected override void OnDestroy()
	{
		DestroyModels();
	}

	void DestroyModels()
	{
		viewRoot?.Destroy();
		viewRoot = null;
		viewRenderer = null;
		armsRenderer = null;
		viewFx = null;

		worldRoot?.Destroy();
		worldRoot = null;
		worldRenderer = null;
		worldFx = null;
	}

	void CreateViewModel()
	{
		if ( Data.ViewModel is null || viewRoot.IsValid() ) return;

		viewRoot = new GameObject( true, "ViewModel " + Data.ShortName );
		viewRoot.NetworkMode = NetworkMode.Never;
		viewRoot.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

		var go = new GameObject( true, "Viewmodel" );
		go.Parent = viewRoot;
		go.NetworkMode = NetworkMode.Never;

		viewRenderer = go.Components.Create<SkinnedModelRenderer>();
		viewRenderer.Model = Data.ViewModel;
		viewRenderer.CreateAttachments = true;
		viewRenderer.CreateBoneObjects = true;
		viewRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		viewRenderer.RenderOptions.Game = false;
		viewRenderer.RenderOptions.Overlay = true; // поверх мира: не проваливается в стены
		if ( Data.ViewModelBodyGroups != 0 ) viewRenderer.BodyGroups = Data.ViewModelBodyGroups;
		if ( Data.ViewModelGraph is not null )
		{
			viewRenderer.UseAnimGraph = true;
			viewRenderer.Animation.Graph = Data.ViewModelGraph;
		}

		if ( Data.ArmsModel is not null )
		{
			var arms = new GameObject( true, "Arms" );
			arms.Parent = go;
			arms.NetworkMode = NetworkMode.Never;
			armsRenderer = arms.Components.Create<SkinnedModelRenderer>();
			armsRenderer.Model = Data.ArmsModel;
			armsRenderer.BoneMergeTarget = viewRenderer;
			armsRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			armsRenderer.RenderOptions.Game = false;
			armsRenderer.RenderOptions.Overlay = true;
			if ( Data.ArmsBodyGroups != 0 ) armsRenderer.BodyGroups = Data.ArmsBodyGroups;
		}

		viewFx = go.Components.Create<BaseWeaponModel>();
		viewFx.Renderer = viewRenderer;
		viewFx.MuzzleGameObject = viewRenderer.GetAttachmentObject( "muzzle" );
		viewFx.ShellEjectGameObject = viewRenderer.GetAttachmentObject( "eject" );
		viewFx.MuzzleEffect = GameObject.GetPrefab( MuzzlePrefab );
		viewFx.TracerEffect = GameObject.GetPrefab( TracerPrefab );
		viewFx.DeploySound = Data.DeploySound;

		drawBlend = 0f;
		lastEye = Holder.EyeAngles;
	}

	void CreateWorldModel( bool local )
	{
		if ( Data.WorldModel is null || worldRoot.IsValid() || Holder?.Body is null ) return;

		var hand = Holder.Body.GetBoneObject( "hold_r" ) ?? Holder.Body.GameObject;

		worldRoot = new GameObject( true, "WorldModel " + Data.ShortName );
		worldRoot.NetworkMode = NetworkMode.Never;
		worldRoot.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		worldRoot.Parent = hand;
		worldRoot.LocalTransform = global::Transform.Zero;

		worldRenderer = worldRoot.Components.Create<SkinnedModelRenderer>();
		worldRenderer.Model = Data.WorldModel;
		worldRenderer.UseAnimGraph = false;
		worldRenderer.CreateAttachments = true;
		// Своё оружие в руках у тела видно только тенью (как и само тело)
		worldRenderer.RenderType = local ? ModelRenderer.ShadowRenderType.ShadowsOnly : ModelRenderer.ShadowRenderType.On;

		worldFx = worldRoot.Components.Create<BaseWeaponModel>();
		worldFx.Renderer = worldRenderer;
		worldFx.MuzzleGameObject = worldRenderer.GetAttachmentObject( "muzzle" );
		worldFx.MuzzleEffect = local ? null : GameObject.GetPrefab( MuzzlePrefab );
		worldFx.TracerEffect = local ? null : GameObject.GetPrefab( TracerPrefab );
	}

	// =====================================================================
	//  Задачи
	// =====================================================================
	/// <summary>Поставить задачу по правилам приоритета (как TrySetTask в MW Base).</summary>
	public bool TrySetTask( WeaponTask task )
	{
		if ( current is not null && task.Priority <= current.Priority ) return false;
		if ( !task.CanStart( this ) ) return false;
		ForceTask( task );
		return true;
	}

	void ForceTask( WeaponTask task )
	{
		if ( current is not null && current != task )
			current.OnInterrupted( this );

		current = task;
		task.Elapsed = 0f;
		task.OnStart( this );
	}

	/// <summary>Прервать текущую задачу (например, перезарядку при беге).</summary>
	public void CancelTask()
	{
		if ( current is null ) return;
		current.OnInterrupted( this );
		current = null;
	}

	void TickTasks( float dt )
	{
		if ( current is null ) return;

		var task = current;
		task.Elapsed += dt;
		if ( task.Tick( this, dt ) && current == task )
			current = null;

		// После выстрела у болтовки — передёрнуть затвор
		if ( current is null && rechamberPending )
		{
			rechamberPending = false;
			if ( Clip > 0 ) ForceTask( taskRechamber );
		}
	}

	// =====================================================================
	//  Логика владельца (каждый кадр, пока оружие в руках)
	// =====================================================================
	public struct OwnerInput
	{
		public bool AttackPressed, AttackDown, AimDown, ReloadPressed, FireModePressed;
		public bool MustLower;      // бег, перелазка, переход в лёжа: оружие опущено
		public bool CancelReload;   // бег отменяет перезарядку (если сервер не разрешает перезарядку на бегу)
	}

	public void OwnerUpdate( float dt, in OwnerInput input )
	{
		if ( !IsOut ) return;

		TriggerHeld = input.AttackDown;

		if ( input.CancelReload && current is ReloadTask )
			CancelTask();

		TickTasks( dt );

		if ( current is not HolsterTask and not DeployTask )
		{
			if ( input.AttackPressed && !input.MustLower )
			{
				if ( Clip <= 0 )
				{
					DryFire();
					if ( Reserve > 0 && Holder.AutoReload ) TrySetTask( taskReload );
				}
				else
				{
					TrySetTask( taskFire );
				}
			}
			else if ( input.AttackDown && FireMode == FireModes.Auto && current is null && Clip > 0 && !input.MustLower )
			{
				// Держали спуск во время другой задачи (смена режима, затвор): продолжаем огонь
				TrySetTask( taskFire );
			}

			if ( input.ReloadPressed ) TrySetTask( taskReload );

			if ( input.FireModePressed && HasMultipleFireModes ) TrySetTask( taskFireMode );
		}

		// Прицел
		bool canAim = input.AimDown && !input.MustLower && Holder.CanUseWeapon && !Holder.BlockWeapon
			&& (current is null || current.AllowsAim);
		float aimSpeed = 1f / MathF.Max( Data.AdsTime, 0.05f );
		AimDelta = MathX.Clamp( AimDelta + (canAim ? dt : -dt * 1.3f) * aimSpeed, 0f, 1f );

		// Разброс и очередь остывают
		coneAdd = MathF.Max( 0f, coneAdd - Data.ConeRecovery * dt );
		if ( sinceLastShot > Data.FireInterval * 2.5f + 0.05f ) sprayRounds = 0;

		UpdateViewModelParams();
	}

	public bool HasMultipleFireModes
	{
		get
		{
			int n = 0;
			foreach ( var m in new[] { FireModes.Semi, FireModes.Burst, FireModes.Auto } )
				if ( Data.FireModes.HasFlag( m ) ) n++;
			return n > 1;
		}
	}

	public void CycleFireMode()
	{
		var order = new[] { FireModes.Auto, FireModes.Burst, FireModes.Semi };
		int i = Array.IndexOf( order, FireMode );
		for ( int k = 1; k <= order.Length; k++ )
		{
			var next = order[(i + k) % order.Length];
			if ( Data.FireModes.HasFlag( next ) )
			{
				FireMode = next;
				break;
			}
		}

		if ( Data.FireModeSound is not null ) Sound.Play( Data.FireModeSound, Holder.EyePosition );
		Holder.Notify( "ОРУЖИЕ", "РЕЖИМ: " + FireModeName( FireMode ), FpsPlayer.NoticeKind.Info, 1.2f );
	}

	public static string FireModeName( FireModes m ) => m switch
	{
		FireModes.Auto => "АВТО",
		FireModes.Burst => "ОЧЕРЕДЬ",
		_ => "ОДИНОЧНЫЙ"
	};

	// =====================================================================
	//  Выстрел
	// =====================================================================
	public void ShootOnce( float interval )
	{
		Clip--;
		nextShotTime = MathF.Max( nextShotTime, Time.Now ) + interval;
		sinceLastShot = 0;

		var aim = Holder.AimRay;
		var hitPos = Vector3.Zero;

		for ( int p = 0; p < Math.Max( 1, Data.Pellets ); p++ )
		{
			var dir = SpreadDirection( aim.Forward, Cone );
			var end = aim.Position + dir * (Data.Range * 39.37f);
			var tr = Scene.Trace.Ray( aim.Position, end )
				.IgnoreGameObjectHierarchy( Holder.GameObject )
				.WithoutTags( "trigger", "ragdoll" )
				.UseHitboxes()
				.Run();

			var point = tr.Hit ? tr.HitPosition : end;
			if ( p == 0 ) hitPos = point;
			viewFx?.DoTracerEffect( point, null );

			Holder.OnWeaponHitscan( this, tr );
		}

		// Отдача (MW Base: CalculateRecoil) — двигает настоящий прицел
		int spray = Math.Min( sprayRounds, Data.RecoilSprayCap );
		float grow = 1f + spray * Data.RecoilSprayGrowth;
		float adsScale = MathX.Lerp( 1f, Data.RecoilAdsScale, AimDelta );
		float vertical = Game.Random.Float( Data.RecoilVertical.x, Data.RecoilVertical.y ) * grow * adsScale * Holder.RecoilScale;
		float horizontal = Game.Random.Float( Data.RecoilHorizontal.x, Data.RecoilHorizontal.y ) * adsScale * Holder.RecoilScale;
		Holder.ApplyAimRecoil( vertical, horizontal );

		// Визуальная отдача: камера и модель
		Holder.AddCameraPunch( -Data.VisualKick * adsScale, horizontal * 1.5f, 0f );
		kickVel += new Vector3( -Data.VisualKick * 22f * adsScale, 0f, Data.VisualKick * 4f );
		kickAngVel += new Angles( -Data.VisualKick * 55f * adsScale, horizontal * 30f, horizontal * 40f );

		sprayRounds++;
		coneAdd = MathF.Min( coneAdd + Data.ConeIncrease, MathF.Max( 0f, Data.ConeMax - Data.ConeHip ) );

		if ( Data.RechamberTime > 0f ) rechamberPending = true;

		// Эффекты у себя сразу, остальным — событием
		VmSet( "b_empty", Clip <= 0 );
		viewFx?.OnAttack( hitPos, null );
		if ( Data.FireSound is not null ) Sound.Play( Data.FireSound, Holder.EyePosition );

		Holder.BroadcastWeaponFire( Index, hitPos );
	}

	/// <summary>Случайное направление внутри конуса (градусы), равномерно по площади.</summary>
	static Vector3 SpreadDirection( Vector3 forward, float coneDegrees )
	{
		if ( coneDegrees <= 0.001f ) return forward;

		float r = MathF.Sqrt( Game.Random.Float( 0f, 1f ) ) * coneDegrees * 0.5f;
		float a = Game.Random.Float( 0f, MathF.PI * 2f );
		var rot = Rotation.LookAt( forward );
		var offset = Rotation.From( MathF.Sin( a ) * r, MathF.Cos( a ) * r, 0f );
		return (rot * offset).Forward;
	}

	void DryFire()
	{
		if ( sinceLastShot < 0.25f ) return;
		sinceLastShot = 0;
		if ( Data.DryFireSound is not null ) Sound.Play( Data.DryFireSound, Holder.EyePosition );
		viewFx?.OnDryFire();
	}

	/// <summary>У всех, кроме стрелявшего: эффекты чужого выстрела.</summary>
	public void PlayRemoteFire( Vector3 hitPos )
	{
		if ( Data.FireSound is not null )
			Sound.Play( Data.FireSound, worldRoot.IsValid() ? worldRoot.WorldPosition : Holder.WorldPosition + Vector3.Up * 50f );

		if ( worldFx is not null )
		{
			worldFx.OnAttack( hitPos, null );
			worldFx.DoTracerEffect( hitPos, null );
		}
	}

	// =====================================================================
	//  Перезарядка и смена (вызывают задачи)
	// =====================================================================
	public void OnDeployStart()
	{
		viewFx?.OnDeploy();
		AimDelta = 0f;
	}

	public void OnHolstered()
	{
		IsOut = false;
		AimDelta = 0f;
		DestroyModels();
	}

	public void OnReloadStart( bool empty, float duration )
	{
		VmSet( "b_empty", empty );
		VmSet( "reload_duration", duration );
		VmTrigger( "b_reload" );

		var sounds = empty && Data.ReloadEmptySounds.Count > 0 ? Data.ReloadEmptySounds : Data.ReloadSounds;
		reloadSoundQueue.Clear();
		reloadSoundQueue.AddRange( sounds );
		reloadSoundIndex = 0;
		AimDelta = MathF.Min( AimDelta, 0.5f );

		Holder.BroadcastWeaponReload( Index, empty );
	}

	/// <summary>Магазин вставлен: патроны из запаса в магазин.</summary>
	public void CommitReload( bool empty )
	{
		// Пустая перезарядка досылает патрон затвором; тактическая оставляет патрон в патроннике (+1)
		int target = empty ? Data.ClipSize : Data.MaxLoaded;
		if ( Clip <= 0 ) target = Data.ClipSize;

		int need = Math.Max( 0, target - Clip );
		int take = Math.Min( need, Reserve );
		Clip += take;
		Reserve -= take;
	}

	public void OnReloadFinish()
	{
		VmTrigger( "b_reload_finish" );
	}

	public void OnReloadCancel()
	{
		VmTrigger( "b_reload_cancel" );
		reloadSoundQueue.Clear();
	}

	readonly List<TimedSound> reloadSoundQueue = new();
	int reloadSoundIndex;

	void UpdateReloadSounds()
	{
		if ( current is not ReloadTask r || reloadSoundQueue.Count == 0 ) return;

		while ( reloadSoundIndex < reloadSoundQueue.Count && reloadSoundQueue[reloadSoundIndex].Time <= r.Elapsed )
		{
			var s = reloadSoundQueue[reloadSoundIndex++].Sound;
			if ( s is not null ) Sound.Play( s, Holder.EyePosition );
		}
	}

	/// <summary>Отдать патроны (например, подобрали магазин). Стадия с инвентарём.</summary>
	public void AddReserve( int amount ) => Reserve = Math.Max( 0, Reserve + amount );

	// =====================================================================
	//  Модель от первого лица
	// =====================================================================
	void UpdateViewModelParams()
	{
		UpdateReloadSounds();
		if ( viewRenderer is null ) return;

		VmSet( "ironsights", IsAiming );
		VmSet( "ironsights_fire_scale", IsAiming ? 0.4f : 1f );
		VmSet( "b_grounded", Holder.IsOnGround );
	}

	/// <summary>Поставить модель от первого лица по камере. Вызывает игрок после расчёта камеры.</summary>
	public void PlaceViewModel( CameraComponent cam, float dt, float lowered )
	{
		if ( !viewRoot.IsValid() || cam is null ) return;

		bool hidden = Holder.IsDead || Holder.IsClimbing;
		viewRoot.Enabled = !hidden;
		if ( hidden ) return;

		// Достать / убрать: модель уходит вниз
		float drawTarget = current is HolsterTask ? 0f : 1f;
		float drawSpeed = current is HolsterTask ? 1f / MathF.Max( Data.HolsterTime, 0.05f ) : 1f / MathF.Max( Data.DeployTime, 0.05f );
		drawBlend = MathX.Approach( drawBlend, drawTarget, dt * drawSpeed * 1.2f );
		float draw = Easing.EaseOut( drawBlend );

		// Пружина отдачи
		float k = 180f, d = 22f;
		kickVel += (-kickPos * k - kickVel * d) * dt;
		kickPos += kickVel * dt;
		kickAngVel = kickAngVel + (Angles.Zero - kickAng) * (k * dt) - kickAngVel * (d * dt);
		kickAng += kickAngVel * dt;
		kickPos = kickPos.ClampLength( 6f );

		// Инерция от поворота мыши
		var eye = Holder.EyeAngles;
		var deltaEye = eye - lastEye;
		lastEye = eye;
		float aimCalm = MathX.Lerp( 1f, 0.25f, AimDelta );
		var targetSway = new Angles(
			MathX.Clamp( -deltaEye.pitch * 1.2f, -4f, 4f ),
			MathX.Clamp( -NormalizeYaw( deltaEye.yaw ) * 1.2f, -5f, 5f ),
			MathX.Clamp( -NormalizeYaw( deltaEye.yaw ) * 0.8f, -4f, 4f ) ) * aimCalm;
		swayAng = Angles.Lerp( swayAng, targetSway, MathF.Min( dt * 10f, 1f ) );

		// Покачивание при ходьбе
		float speed = Holder.Velocity.WithZ( 0 ).Length;
		bobPhase += dt * MathX.Clamp( speed / 18f, 0f, 14f );
		float bobAmt = MathX.Clamp( speed / 200f, 0f, 1.2f ) * MathX.Lerp( 1f, 0.12f, AimDelta ) * (Holder.IsOnGround ? 1f : 0.2f);
		var bob = new Vector3( 0f, MathF.Sin( bobPhase ) * 0.35f, -MathF.Abs( MathF.Cos( bobPhase ) ) * 0.3f ) * bobAmt;

		// Опущено (бег, оружие нельзя использовать) и достать/убрать
		float low = MathF.Max( lowered, 1f - draw ) * (1f - AimDelta * 0.8f);
		var lowPos = new Vector3( -2f, -1.5f, -3.5f ) * low + Vector3.Down * (1f - draw) * 8f;
		var lowAng = new Angles( 18f * low + (1f - draw) * 25f, 22f * low, -12f * low );

		var localPos = Data.ViewModelOffset * (1f - AimDelta) + kickPos * 0.1f + bob + lowPos;
		var localRot = (kickAng * 0.05f + swayAng + lowAng).ToRotation();

		// Модель сделана под свой FOV: растягиваем по глубине (как ViewModel в Sandbox от Facepunch, MIT)
		float depth = DepthScale( cam, cam.FieldOfView, Data.ViewModelFov );
		var renderTransform = new Transform( cam.WorldPosition, cam.WorldRotation, new Vector3( depth, 1f, 1f ) );
		viewRoot.WorldTransform = renderTransform.ToWorld( new Transform( localPos, localRot ) );
	}

	void VmSet( string name, bool v ) => viewRenderer?.Animation?.Parameters?.TrySet( name, v );
	void VmSet( string name, float v ) => viewRenderer?.Animation?.Parameters?.TrySet( name, v );
	void VmTrigger( string name ) => viewRenderer?.Animation?.Parameters?.TryTrigger( name );

	static float NormalizeYaw( float y )
	{
		y %= 360f;
		if ( y > 180f ) y -= 360f;
		if ( y < -180f ) y += 360f;
		return y;
	}

	static float DepthScale( CameraComponent camera, float renderFov, float modelFov )
	{
		if ( camera.Orthographic ) return 1f;

		var targetTan = MathF.Tan( modelFov.Clamp( 60f, 120f ).DegreeToRadian() * 0.5f ) * (9f / 16f);
		if ( camera.FovAxis == CameraComponent.Axis.Horizontal )
		{
			var viewport = camera.ScreenRect;
			if ( viewport.Width <= 0f || viewport.Height <= 0f ) return 1f;
			targetTan *= viewport.Width / viewport.Height;
		}

		return targetTan / MathF.Tan( renderFov.Clamp( 1f, 179f ).DegreeToRadian() * 0.5f );
	}
}
