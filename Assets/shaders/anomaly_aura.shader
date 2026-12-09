import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard )]
public struct AnomalyAura : ISurface
{
	[Group( "Rendering" ), Blend( BlendMode.Alpha )] bool Translucent = true;
	[Group( "Rendering" ), TwoSided] bool RenderBackfaces = true;

	[Group( "Aura" ), Color] float3 ShadowColor = float3( 0.04, 0.05, 0.07 );
	[Group( "Aura" ), Color] float3 MistColor = float3( 0.45, 0.52, 0.56 );
	[Group( "Aura" ), Range( 0.0, 1.0 )] float Darkness = 0.65;
	[Group( "Aura" ), Range( 0.0, 3.0 )] float MistIntensity = 0.75;
	[Group( "Aura" ), Range( 0.02, 1.0 )] float Speed = 0.14;
	[Group( "Aura" ), Range( 0.5, 4.0 )] float VerticalStretch = 1.0;

	[Group( "Pulse" ), Range( 0.0, 3.0 )] float ShockStrength = 1.0;
	[Group( "Pulse" ), Range( 0.1, 2.0 )] float ShockSpeed = 0.55;

	[ParameterKey( "RiftPulse" )] float Pulse = 0.0;
	[ParameterKey( "RiftHover" )] float Hover = 0.0;
	[ParameterKey( "RiftPulseAge" )] float PulseAge = 100.0;
	[ParameterKey( "RiftPulseMistBoost" )] float PulseMistBoost = 1.1;

	static float Hash( float2 p )
	{
		p = frac( p * float2( 123.34, 456.21 ) );
		p += dot( p, p + 45.32 );
		return frac( p.x * p.y );
	}

	static float Noise( float2 p )
	{
		float2 i = floor( p );
		float2 f = frac( p );
		f = f * f * ( 3.0 - 2.0 * f );

		return lerp(
			lerp( Hash( i ), Hash( i + float2( 1.0, 0.0 ) ), f.x ),
			lerp( Hash( i + float2( 0.0, 1.0 ) ), Hash( i + float2( 1.0, 1.0 ) ), f.x ),
			f.y
		);
	}

	static float Fbm( float2 p )
	{
		float v = 0.0;
		float a = 0.5;
		for ( int j = 0; j < 4; j++ )
		{
			v += a * Noise( p );
			p = p * 2.05 + float2( 13.7, 9.2 );
			a *= 0.5;
		}
		return v;
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv;
		float2 p = uv * 2.0 - 1.0;
		p.y /= max( VerticalStretch, 0.01 );
		float r = length( p );
		float t = i.Time * Speed * ( 1.0 + Hover * 0.5 );
		float pulse = saturate( Pulse );

		float2 flowUv = p * 2.2 + float2( sin( t * 0.7 ) * 0.3, -t * 0.9 );
		float n1 = Fbm( flowUv );
		float n2 = Fbm( flowUv * 1.8 + float2( n1 * 1.6, -t * 0.5 ) );

		float rDistorted = r + ( n1 - 0.5 ) * 0.38 + ( n2 - 0.5 ) * 0.18;

		float squeeze = pulse * 0.08;
		float darkCloud = ( 1.0 - smoothstep( 0.15, 0.92 - squeeze, rDistorted ) ) * ( 0.45 + 0.55 * n2 );

		float wavePhase = frac( rDistorted * 1.8 - t * 0.85 );
		float pressureWave = smoothstep( 0.0, 0.12, wavePhase ) * ( 1.0 - smoothstep( 0.12, 0.45, wavePhase ) );
		pressureWave *= ( 1.0 - smoothstep( 0.2, 0.88, r ) ) * smoothstep( 0.35, 0.85, n1 );

		float shockR = PulseAge * ShockSpeed;
		float shockD = ( rDistorted - shockR ) / ( 0.05 + 0.08 * shockR );
		float shock = exp( -shockD * shockD ) * exp( -PulseAge * 1.3 ) * smoothstep( 0.3, 0.7, n2 + 0.25 );
		shock *= ( 1.0 - smoothstep( 0.75, 1.0, r ) ) * ShockStrength;

		float coreMist = exp( -rDistorted * 2.8 ) * n2;

		float mistIntensity = MistIntensity + PulseMistBoost * pulse;
		float3 col = lerp( SrgbGammaToLinear( ShadowColor ), SrgbGammaToLinear( MistColor ) * mistIntensity, saturate( coreMist + pressureWave * 0.55 + shock * 0.8 ) );

		float2 pe = uv * 2.0 - 1.0;
		float edgeFade = 1.0 - smoothstep( 0.55, 1.0, max( length( pe ), r ) );

		float alpha = saturate( darkCloud * Darkness + pressureWave * 0.28 + coreMist * 0.35 + shock * 0.3 ) * edgeFade;

		o.Albedo = max( col, 0.0 );
		o.Opacity = alpha;
		o.Unlit = true;
		o.Fog = false;
	}
}