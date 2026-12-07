HEADER
{
	Description = "Eldritch Atmospheric Pressure & Dark Haze";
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

	// Тёмный «синяк» на небе + тусклый болезненный отсвет
	float3 g_vShadowColor < UiType( Color ); Default3( 0.04, 0.05, 0.07 ); UiGroup( "Aura" ); >;
	float3 g_vMistColor < UiType( Color ); Default3( 0.45, 0.52, 0.56 ); UiGroup( "Aura" ); >;
	float g_flDarkness < Default( 0.65 ); Range( 0.0, 1.0 ); UiGroup( "Aura" ); >;
	float g_flMistIntensity < Default( 0.75 ); Range( 0.0, 3.0 ); UiGroup( "Aura" ); >;
	float g_flSpeed < Default( 0.14 ); Range( 0.02, 1.0 ); UiGroup( "Aura" ); >;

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
		for ( int j = 0; j < 4; j++ )
		{
			v += a * Noise( p );
			p = p * 2.05 + float2( 13.7, 9.2 );
			a *= 0.5;
		}
		return v;
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 p = i.vTextureCoords.xy * 2.0 - 1.0;
		float r = length( p );
		float t = g_flTime * g_flSpeed;

		// Медленно ползущие вверх и в стороны сгустки тумана (без радиальной симметрии!)
		float2 flowUv = p * 2.2 + float2( sin( t * 0.7 ) * 0.3, -t * 0.9 );
		float n1 = Fbm( flowUv );
		float n2 = Fbm( flowUv * 1.8 + float2( n1 * 1.6, -t * 0.5 ) );

		// Асимметричная деформация радиуса — полностью ломает форму круга/овала
		float rDistorted = r + ( n1 - 0.5 ) * 0.38 + ( n2 - 0.5 ) * 0.18;

		// 1. Тёмная давящая тень в атмосфере вокруг разлома
		float darkCloud = ( 1.0 - smoothstep( 0.15, 0.92, rDistorted ) ) * ( 0.45 + 0.55 * n2 );

		// 2. Едва заметные рваные волны давления, медленно уходящие в туман
		float wavePhase = frac( rDistorted * 1.8 - t * 0.85 );
		float pressureWave = smoothstep( 0.0, 0.12, wavePhase ) * ( 1.0 - smoothstep( 0.12, 0.45, wavePhase ) );
		pressureWave *= ( 1.0 - smoothstep( 0.2, 0.88, r ) ) * smoothstep( 0.35, 0.85, n1 );

		// 3. Мягкий болезненный просвет в глубине мглы
		float coreMist = exp( -rDistorted * 2.8 ) * n2;

		float3 col = lerp( g_vShadowColor, g_vMistColor * g_flMistIntensity, saturate( coreMist + pressureWave * 0.55 ) );

		// Полное растворение к границам плоскости
		float edgeFade = 1.0 - smoothstep( 0.55, 1.0, r );
		float alpha = saturate( darkCloud * g_flDarkness + pressureWave * 0.28 + coreMist * 0.35 ) * edgeFade;

		return float4( col, alpha );
	}
}