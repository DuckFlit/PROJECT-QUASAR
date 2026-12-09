using Sandbox;
using System;
using System.Collections.Generic;

public sealed class WeatherStormController : Component
{
	[Group( "Ветер" ), Property] public Vector3 WindDirection { get; set; } = new Vector3( -1f, 0.45f, 0f );
	[Group( "Ветер" ), Property] public float BaseWindStrength { get; set; } = 35f;
	[Group( "Ветер" ), Property] public float GustStrength { get; set; } = 150f;
	[Group( "Ветер" ), Property] public float GustSpeed { get; set; } = 0.35f;

	[Group( "Завихрения (Сквозняк)" ), Property] public bool EnableSwirl { get; set; } = true;
	[Group( "Завихрения (Сквозняк)" ), Property] public float SwirlStrength { get; set; } = 12f;
	[Group( "Завихрения (Сквозняк)" ), Property] public float SwirlSpeed { get; set; } = 0.6f;

	[Group( "Шквалы (Плотность)" ), Property] public bool ModulateEmitRate { get; set; } = false;
	[Group( "Шквалы (Плотность)" ), Property] public float BaseEmitRate { get; set; } = 120f;
	[Group( "Шквалы (Плотность)" ), Property] public float GustRateMultiplier { get; set; } = 1.65f;

	[Group( "Отладка" ), Property, ReadOnly] public float CurrentGust { get; private set; }

	private sealed class EffectLayer
	{
		public ParticleEffect Effect;
		public float PhaseOffset;
	}

	private readonly List<EffectLayer> _effects = new();
	private readonly List<ParticleBoxEmitter> _emitters = new();

	protected override void OnStart()
	{
		CacheLayers();
	}

	private void CacheLayers()
	{
		_effects.Clear();
		_emitters.Clear();

		int idx = 0;
		foreach ( var effect in Components.GetAll<ParticleEffect>( FindMode.EverythingInSelfAndDescendants ) )
		{
			effect.Force = true;
			_effects.Add( new EffectLayer
			{
				Effect = effect,
				PhaseOffset = idx * 0.7f
			} );
			idx++;
		}

		foreach ( var emitter in Components.GetAll<ParticleBoxEmitter>( FindMode.EverythingInSelfAndDescendants ) )
		{
			_emitters.Add( emitter );
		}
	}

	protected override void OnUpdate()
	{
		if ( _effects.Count == 0 )
			return;

		float t = Time.Now;
		float gt = t * GustSpeed;

		// Многослойная волна порывов (редкие сильные шквалы + мелкая рябь ветра)
		float wave1 = MathF.Sin( gt );
		float wave2 = MathF.Sin( gt * 2.17f + 1.3f ) * 0.55f;
		float wave3 = MathF.Sin( gt * 4.31f + 2.7f ) * 0.25f;

		float rawGust = (wave1 + wave2 + wave3) / 1.8f;
		float gust01 = Math.Clamp( rawGust * 0.5f + 0.5f, 0f, 1f );

		CurrentGust = gust01 * gust01;

		Vector3 dir = WindDirection.LengthSquared > 0.0001f
			? WindDirection.Normal
			: new Vector3( -1f, 0.4f, 0f );

		float totalWind = BaseWindStrength + GustStrength * CurrentGust;
		Vector3 windVec = dir * totalWind;

		foreach ( var layer in _effects )
		{
			if ( !layer.Effect.IsValid() )
				continue;

			float localFlutter = MathF.Sin( t * 1.9f + layer.PhaseOffset ) * (10f + 18f * CurrentGust);
			layer.Effect.ForceDirection = windVec + new Vector3( 0f, localFlutter, 0f );

			if ( EnableSwirl )
			{
				float swirlWave = MathF.Sin( t * SwirlSpeed + layer.PhaseOffset ) * SwirlStrength * (0.4f + CurrentGust);
				layer.Effect.OrbitalForce = new Vector3( 0f, 0f, swirlWave );
			}
		}

		if ( ModulateEmitRate )
		{
			float rateMult = 1f + (GustRateMultiplier - 1f) * CurrentGust;
			foreach ( var em in _emitters )
			{
				if ( !em.IsValid() )
					continue;

				em.Rate = BaseEmitRate * rateMult;
			}
		}
	}
}