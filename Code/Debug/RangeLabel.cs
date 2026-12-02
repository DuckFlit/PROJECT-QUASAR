using Sandbox;

/// <summary>
/// Подпись в мире для тестового полигона ("Вольт 36", "Щель 24"...).
/// Рисуется отладочным оверлеем, только у того, кто ближе MaxDistance.
/// </summary>
[Title( "Range Label" ), Category( "Quasar/Debug" ), Icon( "label" )]
public sealed class RangeLabel : Component
{
	[Property] public string Text { get; set; } = "";
	[Property] public Vector3 Offset { get; set; } = Vector3.Zero;
	[Property] public Color Color { get; set; } = new Color( 0.93f, 0.95f, 0.9f );
	[Property] public float Size { get; set; } = 14f;
	[Property] public float MaxDistance { get; set; } = 900f;

	protected override void OnUpdate()
	{
		if ( string.IsNullOrWhiteSpace( Text ) ) return;

		var cam = Scene.Camera;
		var pos = WorldPosition + Offset;
		if ( cam is not null && (cam.WorldPosition - pos).Length > MaxDistance ) return;

		DebugOverlay.Text( pos, Text, Size, TextFlag.Center, Color, 0f, false );
	}
}
