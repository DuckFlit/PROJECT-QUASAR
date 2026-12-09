import sbox.surface.v1;

// Данные из Vertex в пиксельную часть (глубина складки ткани).
public struct TarpWindVaryings
{
	public float Fold;
	public float Hang;
};

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct TarpWind : ISurface
{
	public typealias Varyings = TarpWindVaryings;

	[Group( "Rendering" ), TwoSided] bool RenderBackfaces = true;

	[Group( "Material" )] MaterialTexture2D Color;
	[Group( "Material" ), Color] float3 ColorTint = float3( 1.0, 1.0, 1.0 );
	[Group( "Material" ), Range( 0.05, 1.0 )] float RoughnessValue = 0.85;
	[Group( "Material" ), Range( 0.0, 0.5 )] float AmbientBoost = 0.14;
	[Group( "Material" ), Range( 0.0, 1.0 )] float FoldShading = 0.35;

	// Общий ветер (покачивание всего полотна)
	[Group( "Wind" ), Range( 0.0, 25.0 )] float WindStrength = 2.0;
	[Group( "Wind" ), Range( 0.0, 10.0 )] float WindSpeed = 1.5;
	[Group( "Wind" ), Range( 0.005, 0.2 )] float WaveFrequency = 0.03;
	[Group( "Wind" )] float3 WindDir = float3( -1.0, 0.0, 0.2 );
	[Group( "Wind" ), Range( 0.0, 25.0 )] float SagAmount = 0.0;
	[Group( "Wind" ), Range( 1.0, 500.0 )] float SpanWidth = 100.0;

	// Нижний край: свободный подол, верх закреплён
	[Group( "Hem" ), Range( 1.0, 1000.0 )] float HangHeight = 150.0;
	[Group( "Hem" ), Range( 0.0, 40.0 )] float HemFlutter = 10.0;
	[Group( "Hem" ), Range( 0.005, 0.3 )] float HemFrequency = 0.06;
	[Group( "Hem" ), Range( 0.5, 4.0 )] float HemFalloff = 1.6;

	// Анти-клиппинг
	[Group( "Collision" ), Range( 0.0, 1.0 )] float OutwardBias = 0.9;
	[Group( "Collision" )] bool FlipOutward = false;
	[Group( "Debug" )] bool ShowHemMask = false;
	[Group( "Collision" ), Range( 0.0, 80.0 )] float MaxDisplacement = 14.0;

	// Мировая позиция ЦЕНТРА брезента (Vertex работает в мировых координатах)
	[Group( "Wind" )] float3 TarpCenter = float3( 0.0, 0.0, 0.0 );

	public void Vertex( inout WorldVertexInput v, inout Varyings values )
	{
		float3 p = v.Position - TarpCenter;
		float phase = v.Time * WindSpeed;

		float dirLen = length( WindDir );
		float3 dir = dirLen > 0.0001 ? ( WindDir / dirLen ) : float3( -1.0, 0.0, 0.0 );

		// --- закрепление: по ширине (края) и по высоте (верх) ---
		float widthNorm = saturate( abs( p.y ) / max( SpanWidth, 1.0 ) );
		float arch = 1.0 - widthNorm * widthNorm;

		// 0 наверху, 1 на нижнем крае
		float hang = saturate( 0.5 - p.z / max( HangHeight, 1.0 ) );
		hang = pow( max( hang, 0.0001 ), clamp( HemFalloff, 0.5, 4.0 ) );

		// --- общий ветер: качает всё полотно, сильнее к низу ---
		float wave = sin( p.x * WaveFrequency + p.z * WaveFrequency + phase ) * 0.7
		           + cos( p.y * WaveFrequency * 1.4 - phase * 0.8 ) * 0.3;
		float gust = 0.8 + 0.2 * sin( phase * 0.37 + p.x * 0.01 );
		wave += sin( p.x * WaveFrequency * 3.3 - phase * 2.1 ) * 0.18 * arch;

		float3 offset = dir * ( wave * gust * WindStrength * arch * ( 0.25 + 0.75 * hang ) );
		offset.z -= arch * SagAmount;

		// --- подол: бегущие по ширине волны + медленное вздутие ---
		float f1 = sin( p.y * HemFrequency + phase * 1.7 + p.x * 0.02 );
		float f2 = sin( p.y * HemFrequency * 2.3 - phase * 2.9 + 1.7 );
		float f3 = sin( phase * 0.9 + p.y * HemFrequency * 0.5 );
		float flutter = f1 * 0.55 + f2 * 0.25 + f3 * 0.35;     // примерно -1.15 .. 1.15

		// 0..1 : движение только в одну сторону (не уходит за поверхность)
		float oneSided = saturate( 0.5 + 0.5 * flutter / 1.15 );
		float sOut = lerp( flutter, oneSided, OutwardBias );

		float3 n = v.Normal;
		float nLen = length( n );
		n = nLen > 0.0001 ? ( n / nLen ) : float3( 0.0, 0.0, 1.0 );
		n = FlipOutward ? -n : n;

		float3 hemOffset = n * ( sOut * HemFlutter * hang );

		// небольшая боковая качка подола по горизонтали ветра
		float3 hDir = float3( dir.x, dir.y, 0.0 );
		float hLen = length( hDir );
		hDir = hLen > 0.0001 ? ( hDir / hLen ) : float3( -1.0, 0.0, 0.0 );
		hemOffset += hDir * ( flutter * 0.3 * HemFlutter * hang );

		// полотно, вздуваясь наружу, чуть подтягивается вверх
		hemOffset.z += oneSided * HemFlutter * 0.15 * hang;

		offset += hemOffset;

		// ограничитель: смещение не больше MaxDisplacement
		float maxD = max( MaxDisplacement, 0.001 );
		float oLen = length( offset );
		if ( oLen > maxD )
			offset *= maxD / oLen;

		// страховка: NaN/Inf в смещении = вершина пропадает, брезент "невидимый"
		if ( any( isnan( offset ) ) || any( isinf( offset ) ) )
			offset = float3( 0.0, 0.0, 0.0 );

		v.Position += offset;

		values.Hang = hang;

		float baseFold = saturate( 0.5 - 0.5 * wave ) * arch;
		float hemFold = hang * ( 1.0 - oneSided );
		values.Fold = saturate( baseFold * 0.6 + hemFold );
	}

	public void Evaluate( SurfaceInput<Varyings> i, inout SurfaceOutput o )
	{
		float3 texColor = i.Sample( Color, i.Uv ).rgb;
		float3 albedo = texColor * ColorTint;

		o.Albedo = albedo;
		o.Roughness = RoughnessValue;
		o.Metalness = 0.0;
		o.AmbientOcclusion = 1.0 - FoldShading * i.Varyings.Fold;
		o.Normal = i.Normal;
		o.Opacity = 1.0;
		o.Coverage = 1.0;
		o.Emission = albedo * AmbientBoost;
		o.Fog = true;

		if ( ShowHemMask )
		{
			// красный = зона, где ткань колышется; чёрный = закреплено
			o.Albedo = float3( 0.0, 0.0, 0.0 );
			o.Emission = float3( i.Varyings.Hang, 0.0, 0.0 );
		}
	}
}