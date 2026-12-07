HEADER
{
	Description = "Eldritch Atmospheric Reality Tear";
}

FEATURES
{
	#include "common/features.hlsl"
}

MODES
{
	Forward();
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

	BoolAttribute( translucent, true );

	RenderState( CullMode, NONE );
	RenderState( DepthWriteEnable, false );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );

	// Палитра: по умолчанию — холодный пепельно-больной оттенок, а не неон
	float3 g_vEdgeColor < UiType( Color ); Default3( 0.52, 0.62, 0.66 ); UiGroup( "Rift" ); >;
	float3 g_vDeepColor < UiType( Color ); Default3( 0.14, 0.12, 0.18 ); UiGroup( "Rift" ); >;
	float3 g_vRiftFogColor < UiType( Color ); Default3( 0.42, 0.46, 0.50 ); UiGroup( "Atmosphere" ); >;

	float g_flCoreWidth < Default( 0.11 ); Range( 0.02, 0.30 ); UiGroup( "Rift" ); >;
	float g_flEdgeIntensity < Default( 2.2 ); Range( 0.2, 8.0 ); UiGroup( "Rift" ); >;
	float g_flSpeed < Default( 0.18 ); Range( 0.02, 1.5 ); UiGroup( "Rift" ); >;
	float g_flFogBlend < Default( 0.45 ); Range( 0.0, 0.9 ); UiGroup( "Atmosphere" ); >;
	float g_flRadiationGrain < Default( 0.18 ); Range( 0.0, 0.6 ); UiGroup( "Atmosphere" ); >;

	float Hash( float2 p )
	{
		p = frac( p * float2( 123.34, 456.21 ) );
		p += dot( p, p + 45.32 );
		return frac( p.x * p.y );
	}

	float Noise( float2 p )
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

	float Fbm( float2 p )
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

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		float t = g_flTime * g_flSpeed;

		// Многослойное вязкое искривление пространства (Domain Warping)
		float2 q = float2(
			Fbm( float2( uv.x * 3.0, uv.y * 4.0 - t * 0.8 ) ),
			Fbm( float2( uv.x * 3.0 + 5.2, uv.y * 4.0 - t * 0.5 ) )
		);

		float2 r = float2(
			Fbm( float2( uv.x * 5.0 + 2.5 * q.x, uv.y * 7.0 + 2.5 * q.y - t * 1.1 ) ),
			Fbm( float2( uv.x * 5.0 + 2.5 * q.y, uv.y * 7.0 - 2.0 * q.x - t * 0.6 ) )
		);

		float warp = Fbm( float2( uv.x * 4.0 + r.x * 1.8, uv.y * 6.0 + r.y * 1.8 - t ) );

		// Асимметричный «излом» столба — без идеальной синусоиды
		float fracture = ( q.x - 0.5 ) * 0.14 + ( r.x - 0.5 ) * 0.06;
		float dist = abs( ( uv.x + fracture ) - 0.5 );

		// Неравномерная толщина разрыва (местами сжимается, местами рвётся шире)
		float widthMod = 0.65 + 0.75 * warp + 0.25 * sin( uv.y * 3.5 - t * 1.2 );
		float core = g_flCoreWidth * widthMod;

		// 1. Ядро — абсолютная пустота, но с рваной кромкой
		float voidMask = 1.0 - smoothstep( core * 0.55, core, dist );

		// 2. Тонкий нестабильный «ожог» на границе разрыва (не ровная полоса, а рваная)
		float rimBand = smoothstep( core * 0.5, core, dist ) * ( 1.0 - smoothstep( core, core + 0.055, dist ) );
		float rimMask = rimBand * smoothstep( 0.25, 0.85, r.y );

		// 3. Тёмные «прожилки» и дымка, тянущиеся от разлома в стороны
		float tendrils = ( 1.0 - smoothstep( core, 0.44, dist ) ) * pow( warp, 1.6 );

		// 4. Радиационная зернистость (эффект плёнки/помех на сенсоре)
		float grain = ( Hash( floor( uv * 420.0 ) + floor( g_flTime * 24.0 ) * 17.3 ) - 0.5 ) * g_flRadiationGrain;

		// Собираем цвет
		float3 rimCol = g_vEdgeColor * ( rimMask * g_flEdgeIntensity );
		float3 tendrilCol = lerp( g_vDeepColor, g_vEdgeColor * 0.45, r.x ) * tendrils;
		float3 col = rimCol + tendrilCol;

		// Чёрная пустота в центре (чуть-чуть приглушённая туманом, чтобы не выглядела как MS Paint)
		float3 voidCol = g_vRiftFogColor * ( g_flFogBlend * 0.18 );
		col = lerp( col, voidCol, voidMask );

		// Примешиваем цвет тумана к краям и ореолу для посадки в глубину сцены
		col = lerp( col, g_vRiftFogColor, g_flFogBlend * ( 1.0 - voidMask ) * 0.65 );
		col += grain * ( rimMask + tendrils );

		// Плавное исчезновение по краям плоскости и у линии земли
		float sideFade = smoothstep( 0.0, 0.18, uv.x ) * smoothstep( 1.0, 0.82, uv.x );
		float bottomFade = smoothstep( 0.0, 0.10, uv.y );
		float alpha = saturate( voidMask + rimMask * 0.95 + tendrils * 0.85 ) * sideFade * bottomFade;

		return float4( max( col, 0.0 ), alpha );
	}
}