using Sandbox;
using System;
using System.Collections.Generic;

public sealed class AnomalyRift : Component
{
	[Group( "Шейдеры и рендереры" ), Property] public ModelRenderer RiftRenderer { get; set; }
	[Group( "Шейдеры и рендереры" ), Property] public ModelRenderer AuraRenderer { get; set; }
	[Group( "Шейдеры и рендереры" ), Property, Range( 0.02f, 0.25f )] public float PulseCoreBoost { get; set; } = 0.08f;
	[Group( "Шейдеры и рендереры" ), Property, Range( 0f, 8f )] public float PulseIntensityBoost { get; set; } = 3.2f;

	[Group( "3D Обломки" ), Property] public bool SpawnDebris { get; set; } = true;
	[Group( "3D Обломки" ), Property] public List<Model> DebrisModels { get; set; } = new();
	[Group( "3D Обломки" ), Property] public Material DebrisMaterialOverride { get; set; }
	[Group( "3D Обломки" ), Property] public int DebrisCount { get; set; } = 18;
	[Group( "3D Обломки" ), Property] public float DebrisScaleMin { get; set; } = 2f;
	[Group( "3D Обломки" ), Property] public float DebrisScaleMax { get; set; } = 6f;
	[Group( "3D Обломки" ), Property] public float OrbitRadius { get; set; } = 380f;
	[Group( "3D Обломки" ), Property] public float HeightSpread { get; set; } = 1100f;
	[Group( "3D Обломки" ), Property, Range( 0.05f, 15f )] public float OrbitSpeed { get; set; } = 1.6f;
	[Group( "3D Обломки" ), Property, Range( 0f, 1f )] public float AscentRatio { get; set; } = 0.45f;
	[Group( "3D Обломки" ), Property, Range( 5f, 300f )] public float AscentSpeed { get; set; } = 42f;
	[Group( "3D Обломки" ), Property, Range( 0f, 1f )] public float ImpulsePullStrength { get; set; } = 0.12f;

	[Group( "Импульс и комната" ), Property] public PointLight WindowFlashLight { get; set; }
	[Group( "Импульс и комната" ), Property] public Color FlashColor { get; set; } = Color.FromBytes( 110, 190, 255 );
	[Group( "Импульс и комната" ), Property] public float BaseFlashIntensity { get; set; } = 0.15f;
	[Group( "Импульс и комната" ), Property] public SoundEvent PulseSound { get; set; }
	[Group( "Импульс и комната" ), Property] public float PulseMinTime { get; set; } = 8f;
	[Group( "Импульс и комната" ), Property] public float PulseMaxTime { get; set; } = 18f;
	[Group( "Импульс и комната" ), Property] public float CameraShakeStrength { get; set; } = 0.35f;

	[Group( "Реакция на курсор" ), Property] public bool ReactToCursor { get; set; } = true;
	[Group( "Реакция на курсор" ), Property] public float CursorHoverRadius { get; set; } = 650f;
	[Group( "Реакция на курсор" ), Property, Range( 0f, 2f )] public float HoverReactionStrength { get; set; } = 0.85f;
	[Group( "Реакция на курсор" ), Property] public float HoverTremorStrength { get; set; } = 0.14f;

	private enum DebrisMode
	{
		Orbit,
		Ascend
	}

	private class DebrisData
	{
		public GameObject Obj;
		public DebrisMode Mode;
		public float BaseScale;
		public float Angle;
		public float SwingAmp;
		public float Radius;
		public float Height;
		public float Speed;
		public float Phase;
		public float TiltX;
		public float TiltY;
		public Angles BaseRot;
		public Vector3 SpinAxis;
		public float SpinSpeed;
	}

	private readonly List<DebrisData> _debris = new();
	private float _flashBurst;
	private float _smoothImpulse;
	private float _shaderPulse;
	private float _hoverAmount;
	private float _shakeAmount;
	private float _nextPulseTimer;
	private TimeSince _sincePulse = 100f;
	private Vector3 _lastCamOffset;

	protected override void OnStart()
	{
		if ( !RiftRenderer.IsValid() )
			RiftRenderer = Components.Get<ModelRenderer>();

		FindAuraRenderer();

		_nextPulseTimer = Game.Random.Float( 3f, 7f );

		if ( SpawnDebris )
			GenerateDebris();
	}

	private void GenerateDebris()
	{
		ClearDebris();

		var validModels = new List<Model>();
		if ( DebrisModels is not null )
		{
			foreach ( var m in DebrisModels )
			{
				if ( m is not null )
					validModels.Add( m );
			}
		}

		if ( validModels.Count == 0 )
			return;

		float halfHeight = HeightSpread * 0.5f;

		for ( int i = 0; i < DebrisCount; i++ )
		{
			var obj = new GameObject( true, $"RiftDebris_{i}" );
			var mr = obj.Components.Create<ModelRenderer>();

			mr.Model = validModels[Game.Random.Int( 0, validModels.Count - 1 )];

			if ( DebrisMaterialOverride is not null )
				mr.MaterialOverride = DebrisMaterialOverride;

			mr.Tint = Color.FromBytes( 35, 38, 45 );
			mr.RenderType = ModelRenderer.ShadowRenderType.Off;

			float scale = Game.Random.Float( DebrisScaleMin, DebrisScaleMax );
			obj.WorldScale = new Vector3( scale, scale, scale );

			bool isAscender = Game.Random.Float( 0f, 1f ) < AscentRatio;
			bool inRing = !isAscender && (i % 3 != 0);
			float tilt = inRing ? (i % 2 == 0 ? 0.35f : -0.28f) : Game.Random.Float( -0.5f, 0.5f );

			_debris.Add( new DebrisData
			{
				Obj = obj,
				Mode = isAscender ? DebrisMode.Ascend : DebrisMode.Orbit,
				BaseScale = scale,
				Angle = Game.Random.Float( 0f, MathF.Tau ),
				SwingAmp = Game.Random.Float( 0.15f, 0.55f ),
				Radius = isAscender
					? OrbitRadius * Game.Random.Float( 0.25f, 0.9f )
					: OrbitRadius * Game.Random.Float( 0.5f, 1.35f ),
				Height = isAscender
					? Game.Random.Float( -halfHeight, halfHeight )
					: (inRing ? Game.Random.Float( -110f, 110f ) : Game.Random.Float( -halfHeight, halfHeight )),
				Speed = OrbitSpeed * Game.Random.Float( 0.45f, 1.25f ) * (i % 2 == 0 ? 1f : -1f),
				Phase = Game.Random.Float( 0f, MathF.Tau ),
				TiltX = tilt,
				TiltY = Game.Random.Float( -0.2f, 0.2f ),
				BaseRot = new Angles(
					Game.Random.Float( -180f, 180f ),
					Game.Random.Float( -180f, 180f ),
					Game.Random.Float( -180f, 180f )
				),
				SpinAxis = Vector3.Random.Normal,
				SpinSpeed = Game.Random.Float( 1.5f, 6.5f )
			} );
		}
	}

	protected override void OnUpdate()
	{
		float t = Time.Now;
		float halfHeight = HeightSpread * 0.5f;

		UpdateCursorReaction();
		UpdatePulseTimer();
		UpdateDebris( t, halfHeight );
		UpdateShaderImpulses( t );
		UpdateLighting();
		UpdateCameraFeedback( t );
	}

	private void UpdateCursorReaction()
	{
		bool isHovering = false;

		if ( ReactToCursor && Scene.Camera.IsValid() )
		{
			var ray = Scene.Camera.ScreenPixelToRay( Mouse.Position );
			var toCenter = WorldPosition - ray.Position;
			float proj = Vector3.Dot( toCenter, ray.Forward );

			if ( proj > 0f )
			{
				var closestPoint = ray.Position + ray.Forward * proj;
				float xyDist = new Vector2( closestPoint.x - WorldPosition.x, closestPoint.y - WorldPosition.y ).Length;
				bool withinHeight = MathF.Abs( closestPoint.z - WorldPosition.z ) <= halfHeight() * 1.25f;

				if ( withinHeight && xyDist <= CursorHoverRadius )
					isHovering = true;
			}
		}

		float targetHover = isHovering ? HoverReactionStrength : 0f;
		_hoverAmount = _hoverAmount.LerpTo( targetHover, Time.Delta * (isHovering ? 4f : 2f) );
	}

	private float halfHeight() => HeightSpread * 0.5f;

	private void UpdatePulseTimer()
	{
		_nextPulseTimer -= Time.Delta * (1f + _hoverAmount * 0.35f);
		if ( _nextPulseTimer <= 0f )
		{
			float hoverBoost = 1f + _hoverAmount * 0.35f;
			_flashBurst = Game.Random.Float( 0.7f, 1.4f ) * hoverBoost;
			_shaderPulse = MathF.Min( 1.5f, _shaderPulse + 1f * hoverBoost );
			_shakeAmount = MathF.Min( 1.4f, _shakeAmount + 1f * hoverBoost );

			float minT = MathF.Min( PulseMinTime, PulseMaxTime );
			float maxT = MathF.Max( PulseMinTime, PulseMaxTime );
			_nextPulseTimer = Game.Random.Float( minT, maxT );
			_sincePulse = 0;

			if ( PulseSound is not null )
				Sound.Play( PulseSound );
		}

		_flashBurst = _flashBurst.LerpTo( 0f, Time.Delta * 4.0f );
		_smoothImpulse = _smoothImpulse.LerpTo( _flashBurst, Time.Delta * 3.0f );
		_shaderPulse = _shaderPulse.LerpTo( 0f, Time.Delta * 3.2f );
		_shakeAmount = _shakeAmount.LerpTo( 0f, Time.Delta * 5.0f );
	}

	private void UpdateDebris( float t, float halfHeight )
	{
		float speedMult = 1f + _hoverAmount * 0.25f;

		foreach ( var d in _debris )
		{
			if ( !d.Obj.IsValid() )
				continue;

			if ( d.Mode == DebrisMode.Ascend )
			{
				float span = MathF.Max( 10f, HeightSpread );
				d.Height += AscentSpeed * speedMult * Time.Delta;

				if ( d.Height > halfHeight )
				{
					d.Height -= span;
					d.Angle = Game.Random.Float( 0f, MathF.Tau );
					d.Radius = OrbitRadius * Game.Random.Float( 0.25f, 0.9f );
				}

				float progress = Math.Clamp( (d.Height + halfHeight) / span, 0f, 1f );

				// Плавное проявление снизу и растворение сверху без резких скачков размера
				float edgeIn = Math.Clamp( progress / 0.15f, 0f, 1f );
				float edgeOut = Math.Clamp( (1f - progress) / 0.15f, 0f, 1f );
				float visibilityScale = d.BaseScale * MathF.Min( edgeIn, edgeOut );
				d.Obj.WorldScale = new Vector3( visibilityScale, visibilityScale, visibilityScale );

				// Плавное сближение к центру при подъёме + мягкое покачивание
				float funnelRadius = d.Radius * (1.05f - progress * 0.45f) * (1f + _smoothImpulse * ImpulsePullStrength);
				float driftAngle = d.Angle + t * (d.Speed * 0.035f) + MathF.Sin( t * 0.45f + d.Phase ) * 0.2f;

				d.Obj.WorldPosition = WorldPosition + new Vector3(
					MathF.Cos( driftAngle ) * funnelRadius,
					MathF.Sin( driftAngle ) * funnelRadius,
					d.Height
				);

				var spinDelta = Rotation.FromAxis( d.SpinAxis, t * d.SpinSpeed + d.Phase * 25f );
				d.Obj.WorldRotation = d.BaseRot.ToRotation() * spinDelta;
			}
			else
			{
				// Медленный дрейф по дуге вместо быстрых кругов
				float angle = d.Angle
					+ t * (d.Speed * 0.02f) * speedMult
					+ MathF.Sin( t * 0.35f * speedMult + d.Phase ) * d.SwingAmp;

				float radialBreath = 1f + MathF.Sin( t * 0.5f + d.Phase ) * 0.08f + _smoothImpulse * ImpulsePullStrength;
				float x = MathF.Cos( angle ) * d.Radius * radialBreath;
				float y = MathF.Sin( angle ) * d.Radius * radialBreath;
				float z = d.Height + x * d.TiltX + y * d.TiltY + MathF.Sin( t * 0.55f + d.Phase ) * 22f;

				d.Obj.WorldPosition = WorldPosition + new Vector3( x, y, z );

				var spinDelta = Rotation.FromAxis( d.SpinAxis, t * d.SpinSpeed + d.Phase * 25f );
				d.Obj.WorldRotation = d.BaseRot.ToRotation() * spinDelta;
			}
		}
	}

	/// <summary>
	/// Передаёт шейдерам разлома и ауры состояние импульса. Базовый вид (ширина ядра, яркость кромки,
	/// туман) задаётся в материалах (mats/riftssmenu.vmat, mats/riftaura.vmat) и здесь не перезаписывается:
	/// шейдер сам прибавляет к нему импульс.
	///  RiftPulse          0..1.5  сила импульса с "дыханием" (раскрытие ядра, яркость, трещины, линза)
	///  RiftHover          0..1    курсор над разломом (дрожь, ускорение мглы)
	///  RiftPulseAge       сек     время с последнего импульса (волна по разлому, ударное кольцо ауры)
	///  RiftPulseCoreBoost / RiftPulseEdgeBoost / RiftPulseMistBoost — насколько сильно импульс меняет вид
	/// </summary>
	private void UpdateShaderImpulses( float t )
	{
		float tension = _shaderPulse + _hoverAmount * 0.4f;
		float breathe = 0.5f + 0.5f * MathF.Sin( t * (2.5f + _hoverAmount * 6f) );
		float pulse = Math.Clamp( tension * (0.65f + 0.35f * breathe), 0f, 1.5f );
		float age = MathF.Min( _sincePulse, 100f );

		ApplyShaderAttributes( RiftRenderer, pulse, age );
		ApplyShaderAttributes( AuraRenderer, pulse, age );
	}

	private void ApplyShaderAttributes( ModelRenderer renderer, float pulse, float age )
	{
		if ( !renderer.IsValid() || !renderer.SceneObject.IsValid() )
			return;

		var attrs = renderer.SceneObject.Attributes;
		attrs.Set( "RiftPulse", pulse );
		attrs.Set( "RiftHover", _hoverAmount );
		attrs.Set( "RiftPulseAge", age );
		attrs.Set( "RiftPulseCoreBoost", PulseCoreBoost );
		attrs.Set( "RiftPulseEdgeBoost", PulseIntensityBoost );
		attrs.Set( "RiftPulseMistBoost", PulseIntensityBoost * 0.35f );
	}

	/// <summary>Если аура не назначена в инспекторе: ищем рендерер с материалом ауры в сцене.</summary>
	private void FindAuraRenderer()
	{
		if ( AuraRenderer.IsValid() )
			return;

		foreach ( var mr in Scene.GetAllComponents<ModelRenderer>() )
		{
			if ( mr == RiftRenderer ) continue;

			var path = mr.MaterialOverride?.ResourcePath ?? "";
			if ( path.Contains( "aura", StringComparison.OrdinalIgnoreCase ) )
			{
				AuraRenderer = mr;
				return;
			}
		}
	}

	private void UpdateLighting()
	{
		if ( !WindowFlashLight.IsValid() )
			return;

		float intensity = BaseFlashIntensity + _flashBurst + _hoverAmount * 0.25f;
		WindowFlashLight.LightColor = new Color(
			FlashColor.r * intensity,
			FlashColor.g * intensity,
			FlashColor.b * intensity,
			1f
		);
	}

	private void UpdateCameraFeedback( float t )
	{
		if ( !Scene.Camera.IsValid() )
			return;

		var camObj = Scene.Camera.GameObject;
		camObj.WorldPosition -= _lastCamOffset;

		var totalOffset = Vector3.Zero;

		if ( _shakeAmount > 0.01f && CameraShakeStrength > 0f )
		{
			totalOffset += Vector3.Random * (_shakeAmount * CameraShakeStrength);
		}

		if ( _hoverAmount > 0.01f && HoverTremorStrength > 0f )
		{
			float tremorWave = MathF.Sin( t * 47f ) * MathF.Cos( t * 29f );
			totalOffset += new Vector3(
				tremorWave * _hoverAmount * HoverTremorStrength,
				MathF.Cos( t * 41f ) * _hoverAmount * HoverTremorStrength,
				MathF.Sin( t * 53f ) * _hoverAmount * HoverTremorStrength * 0.6f
			);
		}

		_lastCamOffset = totalOffset;
		camObj.WorldPosition += _lastCamOffset;
	}

	private void ClearDebris()
	{
		foreach ( var d in _debris )
		{
			if ( d.Obj.IsValid() )
				d.Obj.Destroy();
		}
		_debris.Clear();
	}

	protected override void OnDisabled() => ClearDebris();
	protected override void OnDestroy() => ClearDebris();
}