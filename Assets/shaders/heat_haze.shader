import sbox.surface.v1;

[Features( FeatureSet.Sbox ), VertexLayout( VertexLayout.Standard ), ShaderFlag( "NeedsLightProbe" )]
public struct HeatHazeSurface : ISurface
{
	[Group( "Rendering" ), TwoSided] bool RenderBackfaces = true;

	[Group( "Heat Haze" ), Range( 0.0, 20.0 )] float WaveAmplitude = 3.5;
	[Group( "Heat Haze" ), Range( 0.005, 0.25 )] float WaveFrequency = 0.04;
	[Group( "Heat Haze" ), Range( 0.0, 0.95 )] float OpacityAmount = 0.22;
	[Group( "Heat Haze" ), Color] float3 HazeTint = float3( 1.0, 0.92, 0.78 );

	public float3 Displace( VertexSurfaceInput i )
	{
		float3 pos = i.Position;

		float w1 = sin( pos.x * WaveFrequency + pos.z * ( WaveFrequency * 1.6 ) );
		float w2 = cos( pos.y * WaveFrequency - pos.x * ( WaveFrequency * 0.7 ) );
		float wave = ( w1 * 0.65 + w2 * 0.35 ) * WaveAmplitude;

		return float3( wave * 0.4, wave * 0.25, wave );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv;

		// Мягкое затухание к краям полотна, чтобы не было резких квадратных границ
		float edgeX = sin( saturate( uv.x ) * 3.14159265 );
		float edgeY = sin( saturate( uv.y ) * 3.14159265 );
		float softMask = saturate( edgeX * edgeY );

		o.Albedo = HazeTint;
		o.Roughness = 0.2;
		o.Metalness = 0.0;
		o.AmbientOcclusion = 1.0;
		o.Normal = i.Normal;
		o.Opacity = saturate( softMask * OpacityAmount );
		o.Coverage = 1.0;
		o.Emission = HazeTint * ( softMask * OpacityAmount * 0.35 );
		o.Fog = true;
	}
}