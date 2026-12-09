using Sandbox;
using System;

public enum MenuActionType
{
	LoadScene,
	TogglePanel,
	FocusCamera,
	OpenUrl,
	OpenSettings,
	QuitGame,
	CustomOnly
}

public sealed class MenuInteractable : Component
{
	[Group( "Метка" ), Property] public string Title { get; set; } = "ПУНКТ МЕНЮ";
	[Group( "Метка" ), Property] public string Subtitle { get; set; } = "ОПИСАНИЕ ДЕЙСТВИЯ";
	[Group( "Метка" ), Property] public string ActionHint { get; set; } = "ЛКМ";
	[Group( "Метка" ), Property] public Vector3 LabelOffset { get; set; } = new Vector3( 0, 0, 20 );

	[Group( "Подсветка на стене" ), Property] public PointLight HoverLight { get; set; }
	[Group( "Подсветка на стене" ), Property] public Color HoverLightColor { get; set; } = Color.FromBytes( 255, 190, 90 );
	[Group( "Подсветка на стене" ), Property, Range( 0f, 3f )] public float HoverLightIntensity { get; set; } = 0.6f;
	[Group( "Подсветка на стене" ), Property] public float HoverLerpSpeed { get; set; } = 10f;

	[Group( "Действие" ), Property] public MenuActionType ActionType { get; set; } = MenuActionType.LoadScene;

	[Group( "Действие" ), Property, ShowIf( nameof( ActionType ), MenuActionType.LoadScene )]
	public SceneFile TargetScene { get; set; }

	[Group( "Действие" ), Property, ShowIf( nameof( ActionType ), MenuActionType.TogglePanel )]
	public GameObject PanelToToggle { get; set; }

	[Group( "Действие" ), Property, ShowIf( nameof( ActionType ), MenuActionType.FocusCamera )]
	public GameObject CameraTarget { get; set; }

	[Group( "Действие" ), Property, ShowIf( nameof( ActionType ), MenuActionType.FocusCamera )]
	public float CameraLerpSpeed { get; set; } = 5.0f;

	[Group( "Действие" ), Property, ShowIf( nameof( ActionType ), MenuActionType.OpenUrl )]
	public string Url { get; set; } = "https://convergence-re.fandom.com/ru/wiki/Convergence_RE_Вики";

	[Group( "Действие" ), Property] public SoundEvent CustomClickSound { get; set; }
	[Group( "Действие" ), Property] public Action OnClicked { get; set; }

	public bool IsHovered => _isHovered;
	public float HoverWeight => _hoverWeight;

	private bool _isHovered;
	private float _hoverWeight;

	private static GameObject _activeCameraTarget;
	private static float _activeLerpSpeed = 5.0f;

	protected override void OnStart()
	{
		UpdateHoverLight();
	}

	protected override void OnUpdate()
	{
		var target = _isHovered ? 1f : 0f;
		if ( !MathF.Abs( _hoverWeight - target ).AlmostEqual( 0f, 0.0005f ) )
		{
			_hoverWeight = _hoverWeight.LerpTo( target, Math.Clamp( Time.Delta * HoverLerpSpeed, 0f, 1f ) );

			if ( MathF.Abs( _hoverWeight - target ) < 0.002f )
				_hoverWeight = target;

			UpdateHoverLight();
		}

		if ( _activeCameraTarget.IsValid() && _activeCameraTarget == CameraTarget && Scene.Camera.IsValid() )
		{
			var cam = Scene.Camera.GameObject;
			cam.WorldPosition = Vector3.Lerp( cam.WorldPosition, _activeCameraTarget.WorldPosition, Time.Delta * _activeLerpSpeed );
			cam.WorldRotation = Rotation.Slerp( cam.WorldRotation, _activeCameraTarget.WorldRotation, Time.Delta * _activeLerpSpeed );
		}
	}

	private void UpdateHoverLight()
	{
		if ( !HoverLight.IsValid() )
			return;

		if ( _hoverWeight <= 0.005f )
		{
			HoverLight.Enabled = false;
			return;
		}

		HoverLight.Enabled = true;
		float mult = HoverLightIntensity * _hoverWeight;
		HoverLight.LightColor = new Color(
			HoverLightColor.r * mult,
			HoverLightColor.g * mult,
			HoverLightColor.b * mult,
			1f
		);
	}

	public void SetHovered( bool hovered )
	{
		_isHovered = hovered;
	}

	public void Trigger()
	{
		if ( CustomClickSound is not null )
			Sound.Play( CustomClickSound );

		OnClicked?.Invoke();

		switch ( ActionType )
		{
			case MenuActionType.LoadScene:
				if ( TargetScene is not null )
					Scene.Load( TargetScene );
				break;

			case MenuActionType.TogglePanel:
				if ( PanelToToggle.IsValid() )
					PanelToToggle.Enabled = !PanelToToggle.Enabled;
				break;

			case MenuActionType.FocusCamera:
				if ( CameraTarget.IsValid() )
				{
					_activeCameraTarget = CameraTarget;
					_activeLerpSpeed = CameraLerpSpeed;
				}
				break;

			case MenuActionType.OpenUrl:
				if ( !string.IsNullOrWhiteSpace( Url ) )
					Game.Overlay.OpenUrl( Url );
				break;

			case MenuActionType.OpenSettings:
				Game.Overlay.ShowSettingsModal();
				break;

			case MenuActionType.QuitGame:
				Game.Close();
				break;

			case MenuActionType.CustomOnly:
				break;
		}
	}

	public Vector3 GetLabelWorldPosition()
	{
		return WorldPosition + LabelOffset;
	}
}
