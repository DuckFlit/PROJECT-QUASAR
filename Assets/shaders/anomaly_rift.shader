HEADER
{
	Description = "Eldritch Atmospheric Reality Tear";
}

//
// Разлом: вертикальный разрыв пространства на плоскости (models/dev/plane.vmdl).
// UV: x поперёк разлома (центр 0.5), y вдоль (0 = у земли).
//
// Что умеет:
//  - рваное чёрное ядро, тонкий нестабильный ожог по кромке со спектральным расслоением;
//  - трещины, расходящиеся от разлома (вспыхивают на импульсе), волна импульса бежит вверх;
//  - глубина внутри пустоты (редкие дрейфующие искры), прожилки и дымка по сторонам;
//  - искажение фона вокруг разлома (линза), мягкое пересечение с геометрией, затухание при взгляде вбок;
//  - туман сцены (Fog) применяется к самому разлому.
//
// Импульсы задаёт компонент AnomalyRift через атрибуты RiftPulse / RiftHover / RiftPulseAge
// (без компонента разлом просто спокойный, настройки материала работают как есть).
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

	// ================= Rift: палитра и форма (холодный пепельно-больной оттенок, а не неон) =================
	float3 g_vEdgeColor < UiType( Color ); Default3( 0.52, 0.62, 0.66 ); UiGroup( "Rift" ); >;
	float3 g_vDeepColor < UiType( Color ); Default3( 0.14, 0.12, 0.18 ); UiGroup( "Rift" ); >;
	float g_flCoreWidth < Default( 0.11 ); Range( 0.02, 0.40 ); UiGroup( "Rift" ); >;
	float g_flEdgeIntensity < Default( 2.2 ); Range( 0.2, 8.0 ); UiGroup( "Rift" ); >;
	float g_flSpeed < Default( 0.18 ); Range( 0.02, 1.5 ); UiGroup( "Rift" ); >;

	// Спектральное расслоение кромки: каналы цвета "рвутся" на разной ширине
	float g_flSpectralFringe < Default( 0.35 ); Range( 0.0, 1.0 ); UiGroup( "Rift" ); >;

	// Трещины, расходящиеся от разлома
	float g_flFractureAmount < Default( 1.0 ); Range( 0.0, 3.0 ); UiGroup( "Rift" ); >;

	// Глубина внутри пустоты: редкие дрейфующие искры
	float g_flVoidDepth < Default( 0.5 ); Range( 0.0, 2.0 ); UiGroup( "Rift" ); >;

	// ================= Atmosphere =================
	float3 g_vRiftFogColor < UiType( Color ); Default3( 0.42, 0.46, 0.50 ); UiGroup( "Atmosphere" ); >;
	float g_flFogBlend < Default( 0.45 ); Range( 0.0, 0.9 ); UiGroup( "Atmosphere" ); >;
	float g_flRadiationGrain < Default( 0.18 ); Range( 0.0, 0.6 ); UiGroup( "Atmosphere" ); >;

	// Сколько тумана сцены (компонент Fog) ложится на разлом. 0 = не применять
	float g_flSceneFog < Default( 0.35 ); Range( 0.0, 1.0 ); UiGroup( "Atmosphere" ); >;

	// ================= Distortion: искажение фона =================
	// Сила "линзы" вокруг разлома, в пикселях экрана
	float g_flRefraction < Default( 18.0 ); Range( 0.0, 80.0 ); UiGroup( "Distortion" ); >;

	// Насколько широко вокруг ядра искажается фон (в долях ширины плоскости)
	float g_flRefractionWidth < Default( 0.12 ); Range( 0.01, 0.5 ); UiGroup( "Distortion" ); >;

	// ================= Blending: посадка в сцену =================
	// Мягкое пересечение с землёй и геометрией, в юнитах. 0 = выключено
	float g_flDepthFeather < Default( 160.0 ); Range( 0.0, 2048.0 ); UiGroup( "Blending" ); >;

	// Затухание, когда на плоскость смотрят сбоку (чтобы не было видно "картонку")
	float g_flGrazingFade < Default( 0.6 ); Range( 0.0, 1.0 ); UiGroup( "Blending" ); >;

	// ================= Импульсы (задаёт AnomalyRift из кода) =================
	float g_flPulse < Attribute( "RiftPulse" ); Default( 0.0 ); >;
	float g_flHover < Attribute( "RiftHover" ); Default( 0.0 ); >;
	float g_flPulseAge < Attribute( "RiftPulseAge" ); Default( 100.0 ); >;
	float g_flPulseCoreBoost < Attribute( "RiftPulseCoreBoost" ); Default( 0.08 ); >;
	float g_flPulseEdgeBoost < Attribute( "RiftPulseEdgeBoost" ); Default( 3.2 ); >;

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

	// "Хребтовый" шум: тонкие ломаные линии для трещин
	float Ridge( float2 p )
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
		return v / 0.9625; // ~0..1
	}

	// Полоса ожога на кромке для заданной ширины ядра
	float RimBand( float dist, float core )
	{
		return smoothstep( core * 0.5, core, dist ) * ( 1.0 - smoothstep( core, core + 0.055, dist ) );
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
		float t = g_flTime * g_flSpeed;
		float pulse = saturate( g_flPulse );

		// Под курсором разлом мелко дрожит
		uv.x += sin( uv.y * 83.0 + g_flTime * 41.0 ) * 0.0025 * g_flHover;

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
		float dx = ( uv.x + fracture ) - 0.5;
		float dist = abs( dx );

		// Волна импульса: яркая полоса бежит от земли вверх и гаснет
		float waveD = ( uv.y - g_flPulseAge * 0.85 ) / 0.06;
		float wave = exp( -waveD * waveD ) * exp( -g_flPulseAge * 1.1 );

		// Неравномерная толщина разрыва (местами сжимается, местами рвётся шире), на импульсе раскрывается
		float widthMod = 0.65 + 0.75 * warp + 0.25 * sin( uv.y * 3.5 - t * 1.2 );
		float core = ( g_flCoreWidth + g_flPulseCoreBoost * pulse ) * widthMod * ( 1.0 + wave * 0.35 );
		float edgeIntensity = g_flEdgeIntensity + g_flPulseEdgeBoost * pulse;

		// 1. Ядро — абсолютная пустота, но с рваной кромкой
		float voidMask = 1.0 - smoothstep( core * 0.55, core, dist );

		// 2. Тонкий нестабильный «ожог» на границе: каналы рвутся на разной ширине (спектральное расслоение)
		float fringe = g_flSpectralFringe * 0.16;
		float3 rimRgb = float3(
			RimBand( dist, core * ( 1.0 + fringe ) ),
			RimBand( dist, core ),
			RimBand( dist, core * ( 1.0 - fringe ) )
		);
		float rimNoise = smoothstep( 0.25, 0.85, r.y );
		rimRgb *= rimNoise * ( 1.0 + wave * 2.5 );
		float rimMask = dot( rimRgb, float3( 0.3333, 0.3334, 0.3333 ) );

		// 3. Тёмные «прожилки» и дымка, тянущиеся от разлома в стороны
		float tendrils = ( 1.0 - smoothstep( core, 0.44, dist ) ) * pow( warp, 1.6 );

		// 4. Трещины в пространстве: тонкие ломаные линии рядом с разломом, вспыхивают на импульсе
		float crackField = Ridge( float2( uv.x * 9.0 + q.x * 2.2, uv.y * 15.0 - t * 0.5 + r.y * 1.5 ) );
		float crackReach = 1.0 - smoothstep( core, core + 0.20 + 0.10 * pulse, dist );
		float crack = smoothstep( 0.80, 0.93, crackField ) * crackReach * ( 1.0 - voidMask ) * g_flFractureAmount;
		float crackGlow = crack * ( 0.25 + 1.8 * pulse + 1.2 * wave );

		// 5. Глубина пустоты: редкие искры, медленно дрейфующие "внутри" (медленнее, чем всё остальное = далеко)
		float2 starGrid = float2( uv.x * 70.0, uv.y * 420.0 - g_flTime * 3.0 );
		float2 starCell = floor( starGrid );
		float starSeed = Hash( starCell );
		float2 starPos = float2( Hash( starCell + 11.7 ), Hash( starCell + 37.3 ) );
		float star = step( 0.965, starSeed ) * ( 1.0 - smoothstep( 0.0, 0.22, length( frac( starGrid ) - starPos ) ) );
		star *= 0.5 + 0.5 * sin( g_flTime * ( 1.5 + starSeed * 4.0 ) + starSeed * 40.0 );
		float voidSparks = star * voidMask * g_flVoidDepth;

		// 6. Радиационная зернистость (эффект плёнки/помех на сенсоре)
		float grain = ( Hash( floor( uv * 420.0 ) + floor( g_flTime * 24.0 ) * 17.3 ) - 0.5 ) * g_flRadiationGrain;

		// ---------------- Цвет ----------------
		float3 rimCol = g_vEdgeColor * rimRgb * edgeIntensity;
		float3 tendrilCol = lerp( g_vDeepColor, g_vEdgeColor * 0.45, r.x ) * tendrils;
		float3 crackCol = g_vEdgeColor * crackGlow * edgeIntensity * 0.6;
		float3 col = rimCol + tendrilCol + crackCol;

		// Чёрная пустота в центре (чуть-чуть приглушённая туманом, чтобы не выглядела плоской заливкой)
		float3 voidCol = g_vRiftFogColor * ( g_flFogBlend * 0.18 ) + g_vEdgeColor * voidSparks * 0.9;
		col = lerp( col, voidCol, voidMask );

		// Примешиваем цвет тумана к краям и ореолу для посадки в глубину сцены
		col = lerp( col, g_vRiftFogColor, g_flFogBlend * ( 1.0 - voidMask ) * 0.65 * ( 1.0 - saturate( crackGlow ) ) );
		col += grain * ( rimMask + tendrils );

		// ---------------- Прозрачность и посадка в сцену ----------------
		float3 worldPos = i.vPositionWithOffsetWs.xyz + g_vHighPrecisionLightingOffsetWs.xyz;

		// Плавное исчезновение по краям плоскости и у линии земли
		float sideFade = smoothstep( 0.0, 0.18, uv.x ) * smoothstep( 1.0, 0.82, uv.x );
		float bottomFade = smoothstep( 0.0, 0.10, uv.y );

		// Мягкое пересечение с геометрией (земля, здания перед разломом)
		float depthFade = 1.0;
		if ( g_flDepthFeather > 0.0 )
		{
			float3 scenePos = Depth::GetWorldPosition( i.vPositionSs.xy );
			depthFade = saturate( distance( scenePos, worldPos ) / g_flDepthFeather );
		}

		// Вид сбоку: плоскость тает, а не превращается в полоску
		float3 viewDir = normalize( g_vCameraPositionWs - worldPos );
		float facing = abs( dot( normalize( i.vNormalWs.xyz ), viewDir ) );
		float grazing = lerp( 1.0, smoothstep( 0.05, 0.45, facing ), g_flGrazingFade );

		float fades = sideFade * bottomFade * depthFade * grazing;
		float alpha = saturate( voidMask + rimMask * 0.95 + tendrils * 0.85 + crack * 0.6 ) * fades;

		// Туман сцены поверх самого разлома
		if ( g_bFogEnabled && g_flSceneFog > 0.0 )
			col = Fog::Apply( worldPos, i.vPositionSs.xy, col, g_flSceneFog );

		// ---------------- Искажение фона (линза) ----------------
		// Фон рядом с разломом "затягивает" к его оси, по краям завихряется шумом
		float lens = exp( -max( dist - core, 0.0 ) / max( g_flRefractionWidth, 0.001 ) ) * ( 1.0 - voidMask * 0.6 );
		lens *= ( 0.75 + 0.5 * warp ) * ( 1.0 + pulse * 1.5 + wave * 2.0 );

		// Производные UV считаем вне ветки (градиенты в ветвлении ненадёжны)
		float2 uvPull = float2( -sign( dx ), ( r.y - 0.5 ) * 0.8 );
		float2 dirSs = UvDirToScreen( uv, uvPull );

		float distortA = 0.0;
		float3 background = 0.0;
		if ( g_flRefraction > 0.0 )
		{
			float2 offsetPx = dirSs * g_flRefraction * lens;

			float2 screenUv = i.vPositionSs.xy * g_vInvViewportSize;
			float2 halfTexel = g_vInvViewportSize * 0.5;
			float2 sampleUv = clamp( screenUv + offsetPx * g_vInvViewportSize, halfTexel, 1.0 - halfTexel );

			background = g_tFrameBufferCopyTexture.SampleLevel( g_sTrilinearMirror, sampleUv * g_vFrameBufferCopyInvSizeAndUvScale.zw, lens * 1.2 ).rgb;
			distortA = saturate( lens * 1.4 ) * fades;
		}

		// Сводим: искажённый фон под разломом, разлом поверх.
		// При обычном смешивании (SRC_ALPHA) итог = lerp( lerp( фон, искажённый, distortA ), разлом, alpha )
		float outA = saturate( distortA + alpha - distortA * alpha );
		float3 outCol = outA > 1e-4
			? ( background * distortA * ( 1.0 - alpha ) + col * alpha ) / outA
			: col;

		return float4( max( outCol, 0.0 ), outA );
	}
}
