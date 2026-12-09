HEADER
{
	Description = "Atmospheric Rain, Wet Snow & Wind Mist Curtain";
}

MODES
{
	Forward();
}

FEATURES
{
	#include "common/features.hlsl"
}

COMMON
{
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput i )
	{
		PixelInput o = ProcessVertex( i );
		return FinalizeVertex( o );
	}
}

PS
{
	#include "common/pixel.hlsl"

	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );
	RenderState( DepthWriteEnable, false );
	RenderState( CullMode, NONE );
	BoolAttribute( translucent, true );

	float3 g_vWeatherColor < UiType( Color ); Default3( 0.72, 0.79, 0.88 ); UiGroup( "Weather" ); >;
	float g_flWeatherAlpha < Default( 0.85 ); Range( 0.0, 1.0 ); UiGroup( "Weather" ); >;
	float g_flWindSlant < Default( 0.22 ); Range( -1.0, 1.0 ); UiGroup( "Weather" ); >;
	float g_flRainIntensity < Default( 0.85 ); Range( 0.0, 2.0 ); UiGroup( "Weather" ); >;
	float g_flSnowIntensity < Default( 0.75 ); Range( 0.0, 2.0 ); UiGroup( "Weather" ); >;
	float g_flMistIntensity < Default( 0.32 ); Range( 0.0, 1.5 ); UiGroup( "Weather" ); >;
	float g_flLayerOffset < Default( 0.0 ); Range( 0.0, 20.0 ); UiGroup( "Weather" ); >;

	float Hash12( float2 p )
	{
		float3 p3 = frac( float3( p.xyx ) * 0.1031 );
		p3 += dot( p3, p3.yzx + 33.33 );
		return frac( ( p3.x + p3.y ) * p3.z );
	}

	float ValueNoise( float2 p )
	{
		float2 i = floor( p );
		float2 f = frac( p );
		float2 u = f * f * ( 3.0 - 2.0 * f );

		float a = Hash12( i );
		float b = Hash12( i + float2( 1.0, 0.0 ) );
		float c = Hash12( i + float2( 0.0, 1.0 ) );
		float d = Hash12( i + float2( 1.0, 1.0 ) );

		return lerp( lerp( a, b, u.x ), lerp( c, d, u.x ), u.y );
	}

	float Fbm( float2 p )
	{
		float v = 0.0;
		float amp = 0.5;
		for ( int k = 0; k < 4; k++ )
		{
			v += amp * ValueNoise( p );
			p = p * 2.03 + float2( 17.1, 31.7 );
			amp *= 0.5;
		}
		return v;
	}

	float RainLayer( float2 uv, float scaleX, float scaleY, float speed, float seed, float gust )
	{
		float slant = g_flWindSlant + gust * 0.12;
		float2 p = uv;
		p.x += p.y * slant;
		p.x *= scaleX;
		p.y *= scaleY;

		float colId = floor( p.x );
		float colRand = Hash12( float2( colId, seed ) );
		float rowSpeed = speed * ( 0.75 + colRand * 0.65 );

		p.y -= g_flTime * rowSpeed + colRand * 19.0;

		float rowId = floor( p.y );
		float cellRand = Hash12( float2( colId, rowId + seed * 13.7 ) );

		if ( cellRand < 0.48 )
			return 0.0;

		float2 f = frac( p );
		float xCenter = 0.2 + 0.6 * Hash12( float2( colId + 3.1, rowId + seed ) );
		float dx = abs( f.x - xCenter );

		float width = smoothstep( 0.055, 0.008, dx );
		float tail = smoothstep( 0.05, 0.25, f.y ) * smoothstep( 0.98, 0.25, f.y );

		return width * tail * ( 0.45 + 0.55 * cellRand );
	}

	float SnowLayer( float2 uv, float gridScale, float fallSpeed, float seed, float gust )
	{
		float2 p = uv * gridScale;
		p.x += p.y * ( g_flWindSlant * 0.7 + gust * 0.18 );
		p.y -= g_flTime * fallSpeed;
		p.x += sin( g_flTime * 0.9 + p.y * 0.45 + seed ) * 0.35;

		float2 id = floor( p );
		float2 f = frac( p ) - 0.5;

		float r1 = Hash12( id + seed * 7.3 );
		float r2 = Hash12( id + seed * 19.1 + 4.2 );

		if ( r1 < 0.55 )
			return 0.0;

		float2 offset = float2(
			( r1 - 0.5 ) * 0.55 + sin( g_flTime * ( 1.2 + r2 ) + r1 * 6.28 ) * 0.14,
			( r2 - 0.5 ) * 0.55
		);

		float dist = length( f - offset );
		float radius = lerp( 0.04, 0.11, r2 );

		float flake = smoothstep( radius, radius * 0.15, dist );
		return flake * ( 0.4 + 0.6 * r2 );
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		float t = g_flTime;

		float gust = sin( t * 0.45 + g_flLayerOffset ) * 0.5 + sin( t * 1.15 + 1.7 ) * 0.5;
		gust = saturate( gust * 0.5 + 0.5 );

		float rainNear = RainLayer( uv + float2( g_flLayerOffset * 0.13, 0.0 ), 42.0, 5.5, 2.9, 1.0 + g_flLayerOffset, gust );
		float rainFar  = RainLayer( uv + float2( g_flLayerOffset * 0.27, 0.0 ), 78.0, 9.0, 2.1, 4.0 + g_flLayerOffset, gust ) * 0.55;
		float rain = ( rainNear + rainFar ) * g_flRainIntensity;

		float snowNear = SnowLayer( uv + float2( g_flLayerOffset * 0.19, 0.0 ), 16.0, 0.42, 2.0 + g_flLayerOffset, gust );
		float snowFar  = SnowLayer( uv + float2( g_flLayerOffset * 0.31, 0.0 ), 30.0, 0.26, 5.0 + g_flLayerOffset, gust ) * 0.55;
		float snow = ( snowNear + snowFar ) * g_flSnowIntensity;

		float2 mistUv1 = uv * float2( 2.2, 1.6 ) + float2( t * ( 0.12 + gust * 0.08 ), -t * 0.03 ) + g_flLayerOffset;
		float2 mistUv2 = uv * float2( 4.1, 3.0 ) + float2( t * 0.21, t * 0.05 ) - g_flLayerOffset * 0.5;
		float mistNoise = Fbm( mistUv1 ) * 0.65 + Fbm( mistUv2 ) * 0.35;
		float mistMask = smoothstep( 0.28, 0.82, mistNoise );
		float bottomBias = lerp( 0.45, 1.25, saturate( uv.y ) );
		float mist = mistMask * bottomBias * g_flMistIntensity * ( 0.8 + 0.35 * gust );

		float edgeFade = smoothstep( 0.0, 0.08, uv.x ) * smoothstep( 1.0, 0.92, uv.x )
		               * smoothstep( 0.0, 0.08, uv.y ) * smoothstep( 1.0, 0.92, uv.y );

		float totalAlpha = saturate( ( rain * 0.65 + snow * 0.85 + mist ) * g_flWeatherAlpha ) * edgeFade;
		float3 col = g_vWeatherColor * ( 0.85 + snow * 0.35 + rain * 0.2 );

		return float4( col, totalAlpha );
	}
}