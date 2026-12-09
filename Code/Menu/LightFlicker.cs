using Sandbox;
using System;

public enum LightFlickerMode
{
	BrokenFluorescent,
	SmoothPulse,
	UnstableVoltage
}

public sealed class LightFlicker : Component
{
	[Group( "Режим" ), Property] public LightFlickerMode Mode { get; set; } = LightFlickerMode.BrokenFluorescent;
	[Group( "Режим" ), Property, Range( 0f, 1f )] public float MinIntensity { get; set; } = 0.08f;
	[Group( "Режим" ), Property, Range( 0.5f, 2f )] public float MaxIntensity { get; set; } = 1.0f;
	[Group( "Режим" ), Property] public float Speed { get; set; } = 1.0f;

	[Group( "Битая лампа" ), Property, ShowIf( nameof( Mode ), LightFlickerMode.BrokenFluorescent )]
	public float CalmMinTime { get; set; } = 2.0f;

	[Group( "Битая лампа" ), Property, ShowIf( nameof( Mode ), LightFlickerMode.BrokenFluorescent )]
	public float CalmMaxTime { get; set; } = 7.0f;

	[Group( "Битая лампа" ), Property, ShowIf( nameof( Mode ), LightFlickerMode.BrokenFluorescent )]
	public float GlitchDurationMin { get; set; } = 0.25f;

	[Group( "Битая лампа" ), Property, ShowIf( nameof( Mode ), LightFlickerMode.BrokenFluorescent )]
	public float GlitchDurationMax { get; set; } = 0.9f;

	[Group( "Звук (опционально)" ), Property] public SoundEvent FlickerSound { get; set; }
	[Group( "Звук (опционально)" ), Property, Range( 0f, 1f )] public float SoundVolume { get; set; } = 0.35f;

	private Light _light;
	private Color _baseColor;
	private float _phase;

	private bool _isGlitching;
	private float _stateTimer;
	private float _nextStepTimer;
	private float _currentMult = 1f;

	protected override void OnStart()
	{
		_light = Components.Get<Light>();
		if ( _light.IsValid() )
		{
			_baseColor = _light.LightColor;
		}

		_phase = Game.Random.Float( 0f, 100f );
		_stateTimer = Game.Random.Float( CalmMinTime, CalmMaxTime );
	}

	protected override void OnUpdate()
	{
		if ( !_light.IsValid() )
			return;

		float mult = Mode switch
		{
			LightFlickerMode.SmoothPulse => EvalSmoothPulse(),
			LightFlickerMode.UnstableVoltage => EvalUnstableVoltage(),
			_ => EvalBrokenFluorescent()
		};

		_light.LightColor = new Color(
			_baseColor.r * mult,
			_baseColor.g * mult,
			_baseColor.b * mult,
			_baseColor.a
		);
	}

	private float EvalSmoothPulse()
	{
		float t = Time.Now * Speed + _phase;
		float wave = MathF.Sin( t * 1.4f ) * 0.65f + MathF.Sin( t * 3.1f ) * 0.35f;
		float norm = wave * 0.5f + 0.5f;
		return MinIntensity.LerpTo( MaxIntensity, norm );
	}

	private float EvalUnstableVoltage()
	{
		float t = Time.Now * Speed + _phase;
		float wave =
			MathF.Sin( t * 13.7f ) * 0.45f +
			MathF.Sin( t * 29.3f ) * 0.35f +
			MathF.Sin( t * 53.1f ) * 0.20f;

		float norm = Math.Clamp( wave * 0.5f + 0.5f, 0f, 1f );
		return MinIntensity.LerpTo( MaxIntensity, norm );
	}

	private float EvalBrokenFluorescent()
	{
		_stateTimer -= Time.Delta;

		if ( _stateTimer <= 0f )
		{
			_isGlitching = !_isGlitching;

			if ( _isGlitching )
			{
				_stateTimer = Game.Random.Float( GlitchDurationMin, GlitchDurationMax );
				_nextStepTimer = 0f;

				if ( FlickerSound is not null )
				{
					var h = Sound.Play( FlickerSound, WorldPosition );
					if ( h.IsValid() )
						h.Volume = SoundVolume;
				}
			}
			else
			{
				_stateTimer = Game.Random.Float( CalmMinTime, CalmMaxTime );
				_currentMult = MaxIntensity;
			}
		}

		if ( !_isGlitching )
			return MaxIntensity;

		_nextStepTimer -= Time.Delta * Speed;
		if ( _nextStepTimer <= 0f )
		{
			_nextStepTimer = Game.Random.Float( 0.03f, 0.09f );
			// Резкие провалы в темноту и вспышки обратно
			_currentMult = Game.Random.Float() > 0.45f
				? MinIntensity
				: Game.Random.Float( MinIntensity, MaxIntensity );
		}

		return _currentMult;
	}
}