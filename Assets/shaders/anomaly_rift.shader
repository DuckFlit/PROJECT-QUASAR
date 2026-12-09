import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard )]
public struct AnomalyRift : ISurface
{
	[Group( "Rendering" ), Blend( BlendMode.Alpha )] bool Translucent = true;
	[Group( "Rendering" ), TwoSided] bool RenderBackfaces = true;

	[Group( "Rift" ), Color] float3 EdgeColor = float3( 0.52, 0.62, 0.66 );
	[Group( "Rift" ), Color] float3 DeepColor = float3( 0.14, 0.12, 0.18 );
	[Group( "Rift" ), Range( 0.02, 0.40 )] float CoreWidth = 0.11;
	[Group( "Rift" ), Range( 0.2, 8.0 )] float EdgeIntensity = 2.2;
	[Group( "Rift" ), Range( 0.02, 1.5 )] float Speed = 0.18;
	[Group( "Rift" ), Range( 0.0, 1.0 )] float SpectralFringe = 0.35;
	[Group( "Rift" ), Range( 0.0, 3.0 )] float FractureAmount = 1.0;
	[Group( "Rift" ), Range( 0.0, 2.0 )] float VoidDepth = 0.5;

	[Group( "Atmosphere" ), Color] float3 RiftFogColor = float3( 0.42, 0.46, 0.50 );
	[Group( "Atmosphere" ), Range( 0.0, 0.9 )] float FogBlend = 0.35;
	[Group( "Atmosphere" ), Range( 0.0, 0.6 )] float RadiationGrain = 0.18;

	[ParameterKey( "RiftPulse" )] float Pulse = 0.0;
	[ParameterKey( "RiftHover" )] float Hover = 0.0;
	[ParameterKey( "RiftPulseAge" )] float PulseAge = 100.0;
	[ParameterKey( "RiftPulseCoreBoost" )] float PulseCoreBoost = 0.08;
	[ParameterKey( "RiftPulseEdgeBoost" )] float PulseEdgeBoost = 3.2;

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
		float2 shift = float2( 19.7, 31.3 );
		for ( int j = 0; j < 5; j++ )
		{
			v += a * Noise( p );
			p = p * 2.04 + shift;
			a *= 0.5;
		}
		return v;
	}

	static float Ridge( float2 p )
	{
		float v = 0.0;
		float a = 0.55;
		for ( int j = 0; j < 3; j++ )
		{
			float n = 1.0 - abs( Noise( p ) * 2.0 - 1.0 );
			v += a * n * n;
			p = p * 2.13 + float2( 7.1, 3.7 );
			a *= 0.5;
		}
		return v / 0.9625;
	}

	static float RimBand( float dist, float core )
	{
		return smoothstep( core * 0.5, core, dist ) * ( 1.0 - smoothstep( core, core + 0.055, dist ) );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv;
		float t = i.Time * Speed;
		float pulse = saturate( Pulse );

		uv.x += sin( uv.y * 83.0 + i.Time * 41.0 ) * 0.0025 * Hover;

		float2 q = float2(
			Fbm( float2( uv.x * 3.0, uv.y * 4.0 - t * 0.8 ) ),
			Fbm( float2( uv.x * 3.0 + 5.2, uv.y * 4.0 - t * 0.5 ) )
		);

		float2 r = float2(
			Fbm( float2( uv.x * 5.0 + 2.5 * q.x, uv.y * 7.0 + 2.5 * q.y - t * 1.1 ) ),
			Fbm( float2( uv.x * 5.0 + 2.5 * q.y, uv.y * 7.0 - 2.0 * q.x - t * 0.6 ) )
		);

		float warp = Fbm( float2( uv.x * 4.0 + r.x * 1.8, uv.y * 6.0 + r.y * 1.8 - t ) );

		float fracture = ( q.x - 0.5 ) * 0.14 + ( r.x - 0.5 ) * 0.06;
		float dx = ( uv.x + fracture ) - 0.5;
		float dist = abs( dx );

		float waveD = ( uv.y - PulseAge * 0.85 ) / 0.06;
		float wave = exp( -waveD * waveD ) * exp( -PulseAge * 1.1 );

		float widthMod = 0.65 + 0.75 * warp + 0.25 * sin( uv.y * 3.5 - t * 1.2 );
		float core = ( CoreWidth + PulseCoreBoost * pulse ) * widthMod * ( 1.0 + wave * 0.35 );
		float edgeIntensity = EdgeIntensity + PulseEdgeBoost * pulse;

		float voidMask = 1.0 - smoothstep( core * 0.55, core, dist );

		float fringe = SpectralFringe * 0.16;
		float3 rimRgb = float3(
			RimBand( dist, core * ( 1.0 + fringe ) ),
			RimBand( dist, core ),
			RimBand( dist, core * ( 1.0 - fringe ) )
		);
		float rimNoise = smoothstep( 0.25, 0.85, r.y );
		rimRgb *= rimNoise * ( 1.0 + wave * 2.5 );
		float rimMask = dot( rimRgb, float3( 0.3333, 0.3334, 0.3333 ) );

		float tendrils = ( 1.0 - smoothstep( core, 0.44, dist ) ) * pow( warp, 1.6 );

		float crackField = Ridge( float2( uv.x * 9.0 + q.x * 2.2, uv.y * 15.0 - t * 0.5 + r.y * 1.5 ) );
		float crackReach = 1.0 - smoothstep( core, core + 0.20 + 0.10 * pulse, dist );
		float crack = smoothstep( 0.80, 0.93, crackField ) * crackReach * ( 1.0 - voidMask ) * FractureAmount;
		float crackGlow = crack * ( 0.25 + 1.8 * pulse + 1.2 * wave );

		float2 starGrid = float2( uv.x * 70.0, uv.y * 420.0 - i.Time * 3.0 );
		float2 starCell = floor( starGrid );
		float starSeed = Hash( starCell );
		float2 starPos = float2( Hash( starCell + 11.7 ), Hash( starCell + 37.3 ) );
		float star = step( 0.965, starSeed ) * ( 1.0 - smoothstep( 0.0, 0.22, length( frac( starGrid ) - starPos ) ) );
		star *= 0.5 + 0.5 * sin( i.Time * ( 1.5 + starSeed * 4.0 ) + starSeed * 40.0 );
		float voidSparks = star * voidMask * VoidDepth;

		float grain = ( Hash( floor( uv * 420.0 ) + floor( i.Time * 24.0 ) * 17.3 ) - 0.5 ) * RadiationGrain;

		float3 edgeCol = SrgbGammaToLinear( EdgeColor );
		float3 deepCol = SrgbGammaToLinear( DeepColor );
		float3 fogCol = SrgbGammaToLinear( RiftFogColor );

		float3 rimCol = edgeCol * rimRgb * edgeIntensity;
		float3 tendrilCol = lerp( deepCol, edgeCol * 0.45, r.x ) * tendrils;
		float3 crackCol = edgeCol * crackGlow * edgeIntensity * 0.6;
		float3 col = rimCol + tendrilCol + crackCol;

		float3 voidCol = fogCol * ( FogBlend * 0.18 ) + edgeCol * voidSparks * 0.9;
		col = lerp( col, voidCol, voidMask );

		col = lerp( col, fogCol, FogBlend * ( 1.0 - voidMask ) * 0.65 * ( 1.0 - saturate( crackGlow ) ) );
		col += grain * ( rimMask + tendrils );

		float sideFade = smoothstep( 0.0, 0.18, uv.x ) * smoothstep( 1.0, 0.82, uv.x );
		float bottomFade = smoothstep( 0.0, 0.10, uv.y );
		float alpha = saturate( voidMask + rimMask * 0.95 + tendrils * 0.85 + crack * 0.6 ) * sideFade * bottomFade;

		o.Albedo = max( col, 0.0 );
		o.Opacity = alpha;
		o.Unlit = true;
		o.Fog = false;
	}
}