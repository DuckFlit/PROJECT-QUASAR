HEADER
{
	Description = "Eldritch Atmospheric Pressure & Dark Haze";
}

//
// Аура разлома: тёмный "синяк" в атмосфере за разломом, рваные волны давления и мгла.
// Ставится на плоскость позади разлома (models/dev/plane.vmdl), UV центр = центр ауры.
//
// Что умеет:
//  - несимметричная тёмная мгла, медленно ползущая вверх, болезненный просвет в глубине;
//  - волны давления, уходящие от центра; на импульсе разлома — ударная волна (кольцо) с искажением фона;
//  - марево: фон за аурой слегка плывёт;
//  - мягкое пересечение с геометрией, затухание при взгляде вбок, туман сцены.
//
// Импульсы задаёт компонент AnomalyRift (атрибуты RiftPulse / RiftHover / RiftPulseAge).
//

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
	#include "common/classes/Depth.hlsl"

	BoolAttribute( translucent, true );
	BoolAttribute( bWantsFBCopyTexture, true );

	RenderState( CullMode, NONE );
	RenderState( DepthWriteEnable, false );
	RenderState( BlendEnable, true );
	RenderState( SrcBlend, SRC_ALPHA );
	RenderState( DstBlend, INV_SRC_ALPHA );

	Texture2D g_tFrameBufferCopyTexture < Attribute( "FrameBufferCopyTexture" ); SrgbRead( false ); >;

	// ================= Aura: тёмный «синяк» на небе + тусклый болезненный отсвет =================
	float3 g_vShadowColor < UiType( Color ); Default3( 0.04, 0.05, 0.07 ); UiGroup( "Aura" ); >;
	float3 g_vMistColor < UiType( Color ); Default3( 0.45, 0.52, 0.56 ); UiGroup( "Aura" ); >;
	float g_flDarkness < Default( 0.65 ); Range( 0.0, 1.0 ); UiGroup( "Aura" ); >;
	float g_flMistIntensity < Default( 0.75 ); Range( 0.0, 3.0 ); UiGroup( "Aura" ); >;
	float g_flSpeed < Default( 0.14 ); Range( 0.02, 1.0 ); UiGroup( "Aura" ); >;

	// Вытянутость ауры по вертикали (1 = круг, >1 = столб вдоль разлома)
	float g_flVerticalStretch < Default( 1.0 ); Range( 0.5, 4.0 ); UiGroup( "Aura" ); >;

	// ================= Pulse: ударная волна от импульса разлома =================
	float g_flShockStrength < Default( 1.0 ); Range( 0.0, 3.0 ); UiGroup( "Pulse" ); >;
	float g_flShockSpeed < Default( 0.55 ); Range( 0.1, 2.0 ); UiGroup( "Pulse" ); >;

	// ================= Distortion: марево и искажение фона =================
	// Постоянное "марево" за аурой, в пикселях экрана
	float g_flHaze < Default( 6.0 ); Range( 0.0, 40.0 ); UiGroup( "Distortion" ); >;

	// Искажение фона ударной волной, в пикселях экрана
	float g_flShockRefraction < Default( 28.0 ); Range( 0.0, 120.0 ); UiGroup( "Distortion" ); >;

	// ================= Blending =================
	float g_flDepthFeather < Default( 320.0 ); Range( 0.0, 4096.0 ); UiGroup( "Blending" ); >;
	float g_flGrazingFade < Default( 0.6 ); Range( 0.0, 1.0 ); UiGroup( "Blending" ); >;
	float g_flSceneFog < Default( 0.5 ); Range( 0.0, 1.0 ); UiGroup( "Blending" ); >;

	// ================= Импульсы (задаёт AnomalyRift из кода) =================
	float g_flPulse < Attribute( "RiftPulse" ); Default( 0.0 ); >;
	float g_flHover < Attribute( "RiftHover" ); Default( 0.0 ); >;
	float g_flPulseAge < Attribute( "RiftPulseAge" ); Default( 100.0 ); >;
	float g_flPulseMistBoost < Attribute( "RiftPulseMistBoost" ); Default( 1.1 ); >;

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

	// Смещение в UV плоскости → направление на экране (через производные UV по пикселям)
	float2 UvDirToScreen( float2 uv, float2 uvDir )
	{
		float2 dx = ddx( uv );
		float2 dy = ddy( uv );
		float det = dx.x * dy.y - dy.x * dx.y;
		if ( abs( det ) < 1e-12 ) return 0.0;

		float2 s = float2( uvDir.x * dy.y - uvDir.y * dy.x, uvDir.y * dx.x - uvDir.x * dx.y ) / det;
		float len = length( s );
		return len > 1e-6 ? s / len : 0.0;
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy;
		float2 p = uv * 2.0 - 1.0;
		p.y /= max( g_flVerticalStretch, 0.01 );
		float r = length( p );
		float t = g_flTime * g_flSpeed * ( 1.0 + g_flHover * 0.5 );
		float pulse = saturate( g_flPulse );

		// Медленно ползущие вверх и в стороны сгустки тумана (без радиальной симметрии!)
		float2 flowUv = p * 2.2 + float2( sin( t * 0.7 ) * 0.3, -t * 0.9 );
		float n1 = Fbm( flowUv );
		float n2 = Fbm( flowUv * 1.8 + float2( n1 * 1.6, -t * 0.5 ) );

		// Асимметричная деформация радиуса — полностью ломает форму круга/овала
		float rDistorted = r + ( n1 - 0.5 ) * 0.38 + ( n2 - 0.5 ) * 0.18;

		// 1. Тёмная давящая тень в атмосфере вокруг разлома (на импульсе на миг сжимается)
		float squeeze = pulse * 0.08;
		float darkCloud = ( 1.0 - smoothstep( 0.15, 0.92 - squeeze, rDistorted ) ) * ( 0.45 + 0.55 * n2 );

		// 2. Едва заметные рваные волны давления, медленно уходящие в туман
		float wavePhase = frac( rDistorted * 1.8 - t * 0.85 );
		float pressureWave = smoothstep( 0.0, 0.12, wavePhase ) * ( 1.0 - smoothstep( 0.12, 0.45, wavePhase ) );
		pressureWave *= ( 1.0 - smoothstep( 0.2, 0.88, r ) ) * smoothstep( 0.35, 0.85, n1 );

		// 3. Ударная волна импульса: рваное кольцо расходится от центра и гаснет
		float shockR = g_flPulseAge * g_flShockSpeed;
		float shockD = ( rDistorted - shockR ) / ( 0.05 + 0.08 * shockR );
		float shock = exp( -shockD * shockD ) * exp( -g_flPulseAge * 1.3 ) * smoothstep( 0.3, 0.7, n2 + 0.25 );
		shock *= ( 1.0 - smoothstep( 0.75, 1.0, r ) ) * g_flShockStrength;

		// 4. Мягкий болезненный просвет в глубине мглы
		float coreMist = exp( -rDistorted * 2.8 ) * n2;

		float mistIntensity = g_flMistIntensity + g_flPulseMistBoost * pulse;
		float3 col = lerp( g_vShadowColor, g_vMistColor * mistIntensity, saturate( coreMist + pressureWave * 0.55 + shock * 0.8 ) );

		// ---------------- Прозрачность и посадка в сцену ----------------
		float3 worldPos = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;

		// Полное растворение к границам плоскости (по реальному UV, а не растянутому)
		float2 pe = uv * 2.0 - 1.0;
		float edgeFade = 1.0 - smoothstep( 0.55, 1.0, max( length( pe ), r ) );

		float depthFade = 1.0;
		if ( g_flDepthFeather > 0.0 )
		{
			float3 scenePos = Depth::GetWorldPosition( i.vPositionSs.xy );
			depthFade = saturate( distance( scenePos, worldPos ) / g_flDepthFeather );
		}

		float3 viewDir = normalize( g_vCameraPositionWs - worldPos );
		float facing = abs( dot( normalize( i.vNormalWs.xyz ), viewDir ) );
		float grazing = lerp( 1.0, smoothstep( 0.05, 0.45, facing ), g_flGrazingFade );

		float fades = edgeFade * depthFade * grazing;
		float alpha = saturate( darkCloud * g_flDarkness + pressureWave * 0.28 + coreMist * 0.35 + shock * 0.3 ) * fades;

		if ( g_bFogEnabled && g_flSceneFog > 0.0 )
			col = Fog::Apply( worldPos, i.vPositionSs.xy, col, g_flSceneFog );

		// ---------------- Марево и ударная волна: искажение фона ----------------
		// Направления считаем вне ветки (градиенты в ветвлении ненадёжны)
		float2 radialSs = UvDirToScreen( uv, r > 1e-4 ? p / r : float2( 0.0, 1.0 ) );
		float2 hazeSs = UvDirToScreen( uv, float2( n2 - 0.5, n1 - 0.5 ) );

		float distortA = 0.0;
		float3 background = 0.0;
		float hazeAmount = ( 1.0 - smoothstep( 0.2, 0.9, r ) ) * length( float2( n2 - 0.5, n1 - 0.5 ) ) * 2.0;
		if ( g_flHaze > 0.0 || g_flShockRefraction > 0.0 )
		{
			float2 offsetPx = hazeSs * g_flHaze * hazeAmount + radialSs * g_flShockRefraction * shock;

			float2 screenUv = i.vPositionSs.xy * g_vInvViewportSize;
			float2 halfTexel = g_vInvViewportSize * 0.5;
			float2 sampleUv = clamp( screenUv + offsetPx * g_vInvViewportSize, halfTexel, 1.0 - halfTexel );

			background = g_tFrameBufferCopyTexture.SampleLevel( g_sTrilinearMirror, sampleUv * g_vFrameBufferCopyInvSizeAndUvScale.zw, shock * 1.5 ).rgb;
			distortA = saturate( hazeAmount * 0.8 + shock ) * fades;
		}

		// Сводим: искажённый фон под аурой, аура поверх (см. anomaly_rift.shader)
		float outA = saturate( distortA + alpha - distortA * alpha );
		float3 outCol = outA > 1e-4
			? ( background * distortA * ( 1.0 - alpha ) + col * alpha ) / outA
			: col;

		return float4( max( outCol, 0.0 ), outA );
	}
}
