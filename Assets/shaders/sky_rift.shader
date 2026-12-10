import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard )]
public struct SkyRift : ISurface
{
	[Group( "Rendering" ), Blend( BlendMode.Alpha )] bool Translucent = true;
	[Group( "Rendering" ), TwoSided] bool RenderBackfaces = true;

	[Group( "Rift Control" ), Range( 0.0, 1.0 ), ParameterKey( "RiftOpen" )]
	float RiftOpen = 1.0;

	[Group( "Rift Control" ), Range( 0.0, 5.0 ), ParameterKey( "RiftGlitch" )]
	float RiftGlitch = 1.0;

	[Group( "Rift Control" ), Range( 0.0, 2.0 ), ParameterKey( "RiftPulse" )]
	float RiftPulse = 0.0;

	[Group( "Rift Palette" ), Color]
	float3 RimColor = float3( 0.72, 0.78, 0.92 );

	[Group( "Rift Palette" ), Color]
	float3 AccentColor = float3( 0.82, 0.42, 0.62 );

	[Group( "Rift Palette" ), Color]
	float3 DeepVoidColor = float3( 0.012, 0.010, 0.026 );

	[Group( "Rift Palette" ), Color]
	float3 NebulaColor = float3( 0.16, 0.11, 0.28 );

	[Group( "Rift Settings" ), Range( 0.04, 0.38 )]
	float MaxWidth = 0.19;

	[Group( "Rift Settings" ), Range( 0.2, 10.0 )]
	float EdgeIntensity = 2.6;

	[Group( "Rift Settings" ), Range( 0.02, 1.5 )]
	float Speed = 0.24;

	[Group( "Rift Settings" ), Range( 0.0, 1.5 )]
	float SpectralFringe = 0.55;

	[Group( "Rift Settings" ), Range( 0.0, 3.0 )]
	float FractureAmount = 1.25;

	[Group( "Rift Settings" ), Range( 0.0, 2.0 )]
	float VoidDepth = 1.1;

	static float Hash( float2 p )
	{
		p = frac( p * float2( 123.34, 456.21 ) );
		p += dot( p, p + 45.32 );
		return frac( p.x * p.y );
	}

	static float Noise( float2 p )
	{
		float2 idx = floor( p );
		float2 f = frac( p );
		f = f * f * ( 3.0 - 2.0 * f );

		return lerp(
			lerp( Hash( idx ), Hash( idx + float2( 1.0, 0.0 ) ), f.x ),
			lerp( Hash( idx + float2( 0.0, 1.0 ) ), Hash( idx + float2( 1.0, 1.0 ) ), f.x ),
			f.y
		);
	}

	static float Fbm( float2 p )
	{
		float v = 0.0;
		float a = 0.5;
		float2 shift = float2( 19.7, 31.3 );
		for ( int k = 0; k < 5; k++ )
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
		for ( int k = 0; k < 3; k++ )
		{
			float n = 1.0 - abs( Noise( p ) * 2.0 - 1.0 );
			v += a * n * n;
			p = p * 2.13 + float2( 7.1, 3.7 );
			a *= 0.5;
		}
		return v / 0.9625;
	}

	static float RimBand( float dist, float core, float width )
	{
		float inner = 1.0 - smoothstep( max( core - width * 0.45, 0.0 ), max( core, 0.001 ), dist );
		float outer = 1.0 - smoothstep( max( core, 0.001 ), core + width, dist );
		return saturate( outer - inner * 0.85 );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float open = saturate( RiftOpen );
		float openFade = smoothstep( 0.0, 0.06, open );
		float pulse = saturate( RiftPulse );

		float2 uv = i.Uv;
		float t = i.Time * Speed;
		float2 p = uv * 2.0 - 1.0;

		// Плавное прорезание неба по вертикали, затем раскрытие вширь
		float ripLength = lerp( 0.08, 1.0, smoothstep( 0.0, 0.55, open ) );
		float normY = abs( p.y ) / max( ripLength, 0.001 );
		float lengthMask = saturate( 1.0 - pow( max( min( normY, 1.0 ), 0.0001 ), 1.75 ) );

		// Двойное органическое искажение пространства (как в AnomalyRift)
		float2 q = float2(
			Fbm( float2( uv.x * 2.8, uv.y * 3.8 - t * 0.7 ) ),
			Fbm( float2( uv.x * 2.8 + 5.2, uv.y * 3.8 - t * 0.45 ) )
		);

		float2 r = float2(
			Fbm( float2( uv.x * 4.8 + 2.4 * q.x, uv.y * 6.5 + 2.4 * q.y - t * 1.0 ) ),
			Fbm( float2( uv.x * 4.8 + 2.4 * q.y, uv.y * 6.5 - 1.9 * q.x - t * 0.55 ) )
		);

		float warp = Fbm( float2( uv.x * 3.6 + r.x * 1.7, uv.y * 5.5 + r.y * 1.7 - t * 0.85 ) );

		// Гравитационная высокочастотная рябь по кромке вместо грубых прямоугольных полос
		float microRipple = sin( uv.y * 95.0 + i.Time * 34.0 + r.x * 8.0 ) * 0.0045 * RiftGlitch * ( 0.35 + pulse );
		float spatialFold = ( q.x - 0.5 ) * 0.22 + ( r.x - 0.5 ) * 0.08 + microRipple;

		float dx = ( p.x + spatialFold ) * 0.5;
		float dist = abs( dx );

		// Форма и ширина раскрытия
		float widthOpen = smoothstep( 0.10, 1.0, open );
		float widthMod = 0.68 + 0.65 * warp + 0.18 * sin( uv.y * 5.0 - t * 1.4 );
		float core = max( MaxWidth * ( 0.06 + 0.94 * widthOpen ) * lengthMask * widthMod * ( 1.0 + pulse * 0.22 ), 0.0015 );

		// Глубокая маска провала в бездну + 3D-затенение внутреннего края ("заворот" пространства)
		float voidMask = ( 1.0 - smoothstep( core * 0.62, core, dist ) ) * openFade * step( 0.001, lengthMask );
		float lipBevel = smoothstep( core * 0.35, core, dist ) * voidMask;

		// Тонкая спектральная аберрация по самой кромке разрыва
		float fringe = SpectralFringe * ( 0.12 + 0.06 * RiftGlitch + 0.08 * pulse );
		float rimWidth = max( ( 0.022 + 0.026 * open ) * lengthMask, 0.006 );
		float3 rimRgb = float3(
			RimBand( dist, core * ( 1.0 + fringe ), rimWidth ),
			RimBand( dist, core, rimWidth ),
			RimBand( dist, core * max( 1.0 - fringe, 0.2 ), rimWidth )
		);

		float rimNoise = smoothstep( 0.22, 0.86, r.y );
		float rimFlicker = 0.88 + 0.12 * sin( i.Time * 17.0 + uv.y * 36.0 );
		rimRgb *= rimNoise * rimFlicker * ( 1.0 + pulse * 1.4 );
		float rimMask = dot( rimRgb, float3( 0.3333, 0.3334, 0.3333 ) ) * openFade * smoothstep( 0.0, 0.08, lengthMask );

		// Объёмные дымчатые шлейфы, расходящиеся от разрыва в небо
		float tendrilReach = core + ( 0.16 + 0.08 * pulse ) * open * lengthMask;
		float tendrils = ( 1.0 - smoothstep( core * 0.85, max( tendrilReach, core + 0.01 ), dist ) )
			* pow( warp, 1.55 ) * openFade * lengthMask;

		// Тонкие пространственные трещины в ткани неба (как треснувшее стекло)
		float crackField = Ridge( float2( uv.x * 9.5 + q.x * 2.1, uv.y * 15.0 - t * 0.55 + r.y * 1.4 ) );
		float crackReach = ( 1.0 - smoothstep( core, core + ( 0.18 + 0.10 * pulse ) * open, dist ) ) * ( 1.0 - voidMask );
		float crack = smoothstep( 0.81, 0.94, crackField ) * crackReach * FractureAmount * ( 0.5 + 0.5 * RiftGlitch ) * openFade * lengthMask;

		// === МНОГОСЛОЙНАЯ ГЛУБИНА ВНУТРИ БЕЗДНЫ ===
		// Слой 1 (ближний): тёмные полупрозрачные вихри дымки поверх провала
		float nearMist = Fbm( float2( uv.x * 5.5 + r.y * 1.2, uv.y * 7.5 - t * 0.9 ) );

		// Слой 2 (средний): глубокие космические волокна туманности с параллакс-смещением
		float2 deepUv = uv + float2( q.x - 0.5, q.y - 0.5 ) * 0.14;
		float midNebula = Ridge( float2( deepUv.x * 6.0, deepUv.y * 9.0 - t * 0.35 ) );

		// Слой 3 (дальний): мелкие звёзды и пыль в глубине разлома
		float2 starGrid = float2( deepUv.x * 75.0, deepUv.y * 360.0 - i.Time * 1.6 );
		float2 starCell = floor( starGrid );
		float starSeed = Hash( starCell );
		float2 starPos = float2( Hash( starCell + 11.7 ), Hash( starCell + 37.3 ) );
		float star = step( 0.968, starSeed ) * ( 1.0 - smoothstep( 0.0, 0.22, length( frac( starGrid ) - starPos ) ) );
		star *= 0.45 + 0.55 * sin( i.Time * ( 1.4 + starSeed * 3.5 ) + starSeed * 40.0 );

		// Сборка цветов в линейном пространстве
		float3 rimCol    = SrgbGammaToLinear( RimColor );
		float3 accentCol = SrgbGammaToLinear( AccentColor );
		float3 voidCol   = SrgbGammaToLinear( DeepVoidColor );
		float3 nebCol    = SrgbGammaToLinear( NebulaColor );

		// Перелив между холодным серебристым и приглушённым аметистово-янтарным оттенком
		float accentMix = smoothstep( 0.35, 0.80, r.x ) * ( 0.45 + 0.55 * pulse );
		float3 dynamicEdge = lerp( rimCol, accentCol, accentMix );

		float intensity = EdgeIntensity * ( 1.0 + pulse * 1.35 );

		// Внешнее свечение: деликатная кромка + тёмно-фиолетовый дым + тонкие трещины
		float3 edgeGlow = dynamicEdge * rimRgb * intensity;
		float3 tendrilCol = lerp( nebCol * 0.65, dynamicEdge * 0.42, r.x ) * tendrils * ( 0.9 + 0.6 * pulse );
		float3 crackCol = lerp( rimCol, accentCol, 0.6 ) * crack * intensity * ( 0.55 + 1.1 * pulse );
		float3 outerCol = edgeGlow + tendrilCol + crackCol;

		// Внутренний объём: глубокий провал + туманность + далёкие звёзды + затемнение у самого края
		float3 innerAbyss = voidCol
			+ nebCol * pow( midNebula, 2.6 ) * ( 0.75 * VoidDepth )
			+ lerp( rimCol, accentCol, 0.4 ) * star * ( 1.15 * VoidDepth ) * ( 1.0 - nearMist * 0.55 );
		innerAbyss = lerp( innerAbyss, nebCol * 0.22, nearMist * 0.35 );
		innerAbyss *= ( 1.0 - lipBevel * 0.65 ); // 3D-тень на внутреннем скосе разрыва

		float3 col = lerp( outerCol, innerAbyss, voidMask * ( 1.0 - rimMask * 0.45 ) );

		// Мягкое затухание к границам плейна — ноль артефактов по краям
		float fadeX = smoothstep( 0.0, 0.20, uv.x ) * ( 1.0 - smoothstep( 0.80, 1.0, uv.x ) );
		float fadeY = smoothstep( 0.0, 0.12, uv.y ) * ( 1.0 - smoothstep( 0.88, 1.0, uv.y ) );
		float boundsFade = fadeX * fadeY;

		float alpha = saturate( voidMask + rimMask * 0.95 + tendrils * 0.85 + crack * 0.75 ) * boundsFade * openFade;

		o.Albedo = max( col * boundsFade * openFade, 0.0 );
		o.Opacity = alpha;
		o.Unlit = true;
		o.Fog = false;
	}
}