using Sandbox;

public sealed class MenuInteractionManager : Component
{
	[Property] public SoundEvent HoverSound { get; set; }
	[Property] public SoundEvent ClickSound { get; set; }
	[Property] public float MaxDistance { get; set; } = 2000f;

	public MenuInteractable CurrentHovered { get; private set; }

	protected override void OnUpdate()
	{
		Mouse.Visibility = MouseVisibility.Visible;

		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return;

		var ray = camera.ScreenPixelToRay( Mouse.Position );
		var tr = Scene.Trace.Ray( ray, MaxDistance ).Run();

		MenuInteractable hitInteractable = null;
		if ( tr.Hit && tr.GameObject.IsValid() )
		{
			hitInteractable = tr.GameObject.Components.Get<MenuInteractable>( FindMode.EverythingInSelfAndAncestors );
		}

		if ( hitInteractable != CurrentHovered )
		{
			CurrentHovered?.SetHovered( false );
			CurrentHovered = hitInteractable;
			CurrentHovered?.SetHovered( true );

			if ( CurrentHovered.IsValid() && HoverSound is not null )
			{
				Sound.Play( HoverSound );
			}
		}

		if ( CurrentHovered.IsValid() && Input.Pressed( "attack1" ) )
		{
			if ( ClickSound is not null )
				Sound.Play( ClickSound );

			CurrentHovered.Trigger();
		}
	}
}