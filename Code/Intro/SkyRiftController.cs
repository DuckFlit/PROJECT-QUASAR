using Sandbox;
using Sandbox.Surfaces;
using System;

public sealed class SkyRiftController : Component
{
	[Group( "Синхронизация" ), Property] public IntroSequenceController IntroController { get; set; }
	[Group( "Синхронизация" ), Property] public float TearStartTime { get; set; } = 42.5f;
	[Group( "Синхронизация" ), Property] public float TearOpenDuration { get; set; } = 3.2f;

	[Group( "Объекты" ), Property] public ModelRenderer RiftRenderer { get; set; }
	[Group( "Объекты" ), Property] public Material BaseRiftMaterial { get; set; }
	[Group( "Объекты" ), Property] public PointLight RiftFlashLight { get; set; }
	[Group( "Объекты" ), Property] public float MaxLightIntensity { get; set; } = 4.0f;

	[Group( "Звук" ), Property] public SoundEvent TearSound { get; set; }
	[Group( "Звук" ), Property, Range( 0f, 1.5f )] public float TearSoundVolume { get; set; } = 1.0f;

	[Group( "Сюрреализм" ), Property, Range( 0f, 3f )] public float BaseGlitch { get; set; } = 1.4f;
	[Group( "Сюрреализм" ), Property, Range( 0f, 5f )] public float OpeningGlitchBoost { get; set; } = 2.6f;

	[Group( "Отладка" ), Property, ReadOnly] public float CurrentOpen { get; private set; }
	[Group( "Отладка" ), Property, ReadOnly] public float CurrentRiftTime { get; private set; }

	private Material _runtimeMaterial;
	private SkyRift _surface;
	private bool _hasSurface;

	private bool _soundPlayed;
	private float _fallbackTime;

	protected override void OnStart()
	{
		_soundPlayed = false;
		_fallbackTime = 0f;
		EnsureRuntimeMaterial();
		ApplyRiftParams( 0f, 0f, 0f );
	}

	protected override void OnUpdate()
	{
		EnsureRuntimeMaterial();

		float time;
		if ( IntroController.IsValid() )
		{
			time = IntroController.CurrentTime;
		}
		else
		{
			_fallbackTime += Time.Delta;
			time = _fallbackTime;
		}

		CurrentRiftTime = time;

		if ( time < TearStartTime )
		{
			CurrentOpen = 0f;
			ApplyRiftParams( 0f, 0f, 0f );
			return;
		}

		if ( !_soundPlayed )
		{
			_soundPlayed = true;
			if ( TearSound is not null )
			{
				var handle = Sound.Play( TearSound );
				if ( handle.IsValid() )
				{
					handle.ListenLocal = true;
					handle.Volume = TearSoundVolume;
				}
			}
		}

		float raw = Math.Clamp( ( time - TearStartTime ) / MathF.Max( 0.05f, TearOpenDuration ), 0f, 1f );
		float eased = 1f - MathF.Pow( 1f - raw, 3f );
		float openingPulse = MathF.Sin( raw * MathF.PI );

		CurrentOpen = eased;
		float glitch = BaseGlitch + openingPulse * OpeningGlitchBoost;

		ApplyRiftParams( CurrentOpen, glitch, openingPulse );
	}

	private void EnsureRuntimeMaterial()
	{
		if ( _hasSurface )
			return;

		var renderer = RiftRenderer ?? Components.Get<ModelRenderer>();
		if ( !renderer.IsValid() )
			return;

		var sourceMat = BaseRiftMaterial ?? renderer.MaterialOverride;
		if ( sourceMat is null )
			return;

		_runtimeMaterial = sourceMat.CreateCopy();
		renderer.MaterialOverride = _runtimeMaterial;

		_surface = new SkyRift( _runtimeMaterial );
		_hasSurface = true;
	}

	private void ApplyRiftParams( float open, float glitch, float pulse )
	{
		var renderer = RiftRenderer ?? Components.Get<ModelRenderer>();
		if ( renderer.IsValid() )
		{
			bool visible = open > 0.002f;
			renderer.Enabled = visible;

			if ( _hasSurface && visible )
			{
				_surface.RiftOpen = open;
				_surface.RiftGlitch = glitch;
				_surface.RiftPulse = pulse;
			}

			if ( renderer.SceneObject.IsValid() )
			{
				renderer.SceneObject.Attributes.Set( "RiftOpen", open );
				renderer.SceneObject.Attributes.Set( "RiftGlitch", glitch );
				renderer.SceneObject.Attributes.Set( "RiftPulse", pulse );
			}
		}

		if ( RiftFlashLight.IsValid() )
		{
			RiftFlashLight.Enabled = open > 0.002f;
			float flicker = 0.85f + 0.15f * MathF.Sin( Time.Now * 24f );
			RiftFlashLight.Radius = 2000f;
			RiftFlashLight.LightColor = Color.FromBytes( 255, 140, 80 ) * ( open * MaxLightIntensity * flicker );
		}
	}
}