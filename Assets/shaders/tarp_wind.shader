HEADER
{
	Description = "Waving Tarp Shader";
}

FEATURES
{
	#include "common/features.hlsl"
}

MODES
{
	VrForward();
	Depth();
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

	float g_flWindSpeed < UiType( Slider ); Range( 0.0, 10.0 ); Default( 2.2 ); UiGroup( "Wind" ); >;
	float g_flWindStrength < UiType( Slider ); Range( 0.0, 50.0 ); Default( 12.0 ); UiGroup( "Wind" ); >;
	float g_flWaveFrequency < UiType( Slider ); Range( 0.01, 0.2 ); Default( 0.025 ); UiGroup( "Wind" ); >;
	float3 g_vWindDir < Default3( -1.0, 0.0, 0.15 ); UiGroup( "Wind" ); >;
	float g_flPinTop < UiType( Slider ); Range( -200.0, 200.0 ); Default( 52.0 ); UiGroup( "Wind" ); >;
	float g_flPinHeight < UiType( Slider ); Range( 10.0, 300.0 ); Default( 105.0 ); UiGroup( "Wind" ); >;
	float g_flSagAmount < UiType( Slider ); Range( 0.0, 100.0 ); Default( 18.0 ); UiGroup( "Wind" ); >;
	float g_flHalfWidth < UiType( Slider ); Range( 10.0, 400.0 ); Default( 157.0 ); UiGroup( "Wind" ); >;

	PixelInput MainVs( VertexInput i )
	{
		// Считаем маску до провисания, чтобы не сбить PinTop
		float pinMask = saturate( ( g_flPinTop - i.vPositionOs.z ) / max( g_flPinHeight, 1.0 ) );
		pinMask = pinMask * pinMask;

		float3 pos = i.vPositionOs.xyz;

		// Плавное провисание дугой к центру (края держатся)
		float normSide = saturate( abs( pos.y ) / max( g_flHalfWidth, 1.0 ) );
		float sag = ( 1.0 - normSide * normSide ) * g_flSagAmount;
		i.vPositionOs.z -= sag;

		float t = g_flTime * g_flWindSpeed;

		float wave1 = 0.5 + 0.5 * sin( pos.x * g_flWaveFrequency + pos.y * g_flWaveFrequency + t );
		float wave2 = 0.5 + 0.5 * cos( pos.z * g_flWaveFrequency * 1.7 - t * 1.6 );
		float gust = ( wave1 * 0.7 + wave2 * 0.3 ) * g_flWindStrength * pinMask;

		i.vPositionOs.xyz += normalize( g_vWindDir ) * gust;

		PixelInput o = ProcessVertex( i );
		return FinalizeVertex( o );
	}
}

PS
{
	#include "common/pixel.hlsl"

	CreateInputTexture2D( Color, Srgb, 8, "", "_color", "Material,10/10", Default3( 1.0, 1.0, 1.0 ) );
	CreateInputTexture2D( Roughness, Linear, 8, "", "_rough", "Material,10/20", Default( 0.85 ) );

	CreateTexture2DWithoutSampler( g_tColor ) < Channel( RGB, Box( Color ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	CreateTexture2DWithoutSampler( g_tRoughness ) < Channel( R, Box( Roughness ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;

	float3 g_vColorTint < UiType( Color ); Default3( 1.0, 1.0, 1.0 ); UiGroup( "Material,10/15" ); >;

	RenderState( CullMode, NONE );

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		Material m = Material::Init();
		m.Albedo = g_tColor.Sample( g_sAniso, i.vTextureCoords.xy ).rgb * g_vColorTint;
		m.Roughness = g_tRoughness.Sample( g_sAniso, i.vTextureCoords.xy ).r;
		m.Normal = i.vNormalWs;
		m.Metalness = 0.0;
		m.AmbientOcclusion = 1.0;

		return ShadingModelStandard::Shade( i, m );
	}
}