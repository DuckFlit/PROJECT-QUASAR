import sbox.surface.v1;

public struct SkyRift : ISurface
{
	[Group( "Color" ), Opacity]
	Texture2D Color;

	[Group( "Rift Control" ), Range( 0, 1 )]
	float RiftOpen = 1.0;

	[Group( "Rift Control" ), Range( 0, 5 )]
	float RiftGlitch = 1.0;

	[Group( "Rift Control" )]
	float RiftTime = 0.0;

	[Group( "Rift Colors" ), Color]
	float3 EdgeColorA = float3( 1.0, 0.45, 0.1 );

	[Group( "Rift Colors" ), Color]
	float3 EdgeColorB = float3( 0.85, 0.15, 1.0 );

	[Group( "Rift Colors" ), Color]
	float3 CoreColor = float3( 1.0, 0.92, 0.85 );

	[Group( "Rift Settings" ), Range( 1, 30 )]
	float GlowIntensity = 14.0;

	[Group( "Rift Settings" ), Range( 0.02, 0.45 )]
	float MaxWidth = 0.18;

	[Group( "Rift Settings" ), Range( 0.1, 8 )]
	float WarpSpeed = 2.4;

	float Hash21( float2 p )
	{
		p = frac( p * float2( 123.34, 456.21 ) );
		p += dot( p, p + 45.32 );
		return frac( p.x * p.y );
	}

	float ValueNoise( float2 p )
	{
		float2 idx = floor( p );
		float2 f = frac( p );
		f = f * f * (3.0 - 2.0 * f);

		float a = Hash21( idx );
		float b = Hash21( idx + float2( 1.0, 0.0 ) );
		float c = Hash21( idx + float2( 0.0, 1.0 ) );
		float d = Hash21( idx + float2( 1.0, 1.0 ) );

		return lerp( lerp( a, b, f.x ), lerp( c, d, f.x ), f.y );
	}

	float Fbm( float2 p )
	{
		float v = 0.0;
		float a = 0.5;
		for ( int k = 0; k < 4; k++ )
		{
			v += a * ValueNoise( p );
			p = p * 2.15 + float2( 17.3, 9.2 );
			a *= 0.5;
		}
		return v;
	}

	float RidgedNoise( float2 p )
	{
		float n = Fbm( p );
		return 1.0 - abs( n * 2.0 - 1.0 );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float4 maskTex = i.Sample( Color, i.Uv );
		float open = saturate( RiftOpen );
		float2 uv = i.Uv;
		float t = RiftTime * WarpSpeed;
		float2 p = uv * 2.0 - 1.0;

		// Горизонтальные глитч-сдвиги
		float bandFast = floor( uv.y * 55.0 + floor( t * 9.0 ) );
		float bandSlow = floor( uv.y * 16.0 - floor( t * 3.5 ) );
		float randFast = Hash21( float2( bandFast, floor( t * 16.0 ) ) );
		float randSlow = Hash21( float2( bandSlow, floor( t * 6.0 ) ) );

		float glitchShift = 0.0;
		if ( randFast > 0.85 )
			glitchShift += (randFast - 0.85) * 0.65 * (randFast > 0.92 ? -1.0 : 1.0);
		if ( randSlow > 0.88 )
			glitchShift += (randSlow - 0.88) * 0.9;
		glitchShift *= RiftGlitch;

		// Плавящаяся линия + рваные зазубрины
		float meltNoise = Fbm( float2( uv.y * 5.0, t * 0.4 ) ) - 0.5;
		float jaggedNoise = RidgedNoise( float2( uv.y * 22.0 - t * 1.8, uv.x * 6.0 ) ) - 0.5;
		float warpedX = p.x + meltNoise * 0.28 + jaggedNoise * 0.09 + glitchShift;

		// Заострение сверху и снизу
		float lengthMask = saturate( 1.0 - pow( max( abs( p.y ), 0.0001 ), 1.65 ) );
		float targetWidth = max( MaxWidth * open * lengthMask, 0.001 );

		// Хроматический RGB-разнос
		float chromaSplit = (0.012 + abs( glitchShift ) * 0.35) * open;
		float distR = abs( warpedX - chromaSplit );
		float distG = abs( warpedX );
		float distB = abs( warpedX + chromaSplit );

		float edgeThick = max( (0.035 + 0.06 * open) * lengthMask, 0.002 );

		float coreMask = 1.0 - smoothstep( targetWidth * 0.45, targetWidth, distG );

		float edgeR = saturate( (1.0 - smoothstep( targetWidth * 0.65, targetWidth + edgeThick, distR )) - coreMask * 0.5 );
		float edgeG = saturate( (1.0 - smoothstep( targetWidth * 0.65, targetWidth + edgeThick, distG )) - coreMask * 0.5 );
		float edgeB = saturate( (1.0 - smoothstep( targetWidth * 0.65, targetWidth + edgeThick, distB )) - coreMask * 0.5 );

		// Мягкое затухание к границам UV
		float boundsFade = smoothstep( 0.0, 0.08, lengthMask ) * smoothstep( 0.0, 0.08, 1.0 - abs( p.x ) );
		float edgeMax = max( edgeR, max( edgeG, edgeB ) );
		float visibility = saturate( coreMask + edgeMax ) * boundsFade * step( 0.002, open );

		float colorMix = Fbm( float2( uv.y * 14.0 + t * 1.1, distG * 18.0 - t * 0.8 ) );
		float flicker = 0.78 + 0.22 * sin( t * 23.0 + uv.y * 48.0 );
		float3 baseEdgeColor = lerp( EdgeColorA, EdgeColorB, colorMix );

		float3 chromaEdge = float3(
			baseEdgeColor.r * edgeR,
			baseEdgeColor.g * edgeG,
			baseEdgeColor.b * edgeB
		);

		float coreNoise = RidgedNoise( float2( uv.x * 14.0 + sin( t * 0.7 ), uv.y * 14.0 - t * 0.9 ) );
		float3 coreGlow = CoreColor * (0.35 + 0.65 * pow( coreNoise, 2.0 )) * coreMask * (GlowIntensity * 0.45);

		o.Albedo = float3( 0.0, 0.0, 0.0 );
		o.Emission = (chromaEdge * GlowIntensity * flicker + coreGlow) * boundsFade;
		o.Roughness = 1.0;
		o.Metalness = 0.0;
		o.Opacity = saturate( visibility * maskTex.a );
	}
};