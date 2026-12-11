using Sandbox;

[Title( "Heat Haze Controller 1" )]
[Category( "Post Processing" )]
[Icon( "local_fire_department" )]
public sealed class HeatHazeController : Component
{
	[Property, Range( 0f, 0.02f )]
	public float Strength { get; set; } = 0.0035f;

	[Property, Range( 0f, 10f )]
	public float Speed { get; set; } = 1.6f;

	[Property, Range( 1f, 120f )]
	public float ScaleX { get; set; } = 38f;

	[Property, Range( 1f, 250f )]
	public float ScaleY { get; set; } = 95f;

	[Property, Range( 0.05f, 1f )]
	public float HorizonStart { get; set; } = 0.62f;

	[Property, Range( 0.02f, 0.8f )]
	public float HorizonSoftness { get; set; } = 0.25f;

	[Property]
	public ModelRenderer? HazePlane { get; set; }

	protected override void OnUpdate()
	{
		if ( HazePlane is null || !HazePlane.IsValid() )
			return;

		var mat = HazePlane.MaterialOverride;
		if ( mat is null )
			return;

		// Безопасно обновляем параметры материала на объекте-слое без вызова рендера вне блока
		var t = Time.Now * Speed;
		mat.Set( "WaveAmplitude", Strength * 1000f );
		mat.Set( "WaveFrequency", ScaleX * 0.001f );
		mat.Set( "HazeTime", t );
	}
}
