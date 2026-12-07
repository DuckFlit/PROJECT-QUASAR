using Sandbox;
using System;

public enum MenuActionType
{
	LoadScene,      // Загрузить другую сцену (карта, лобби)
	TogglePanel,    // Открыть/закрыть UI-панель (настройки, лор, титры)
	FocusCamera,    // Перевести камеру на другую точку
	OpenUrl,        // Открыть ссылку (Discord, Вики)
	QuitGame,       // Выйти из игры
	CustomOnly      // Только кастомное событие OnClicked
}

public sealed class MenuInteractable : Component
{
	[Group( "Метка" ), Property] public string Title { get; set; } = "ПУНКТ МЕНЮ";
	[Group( "Метка" ), Property] public string Subtitle { get; set; } = "ОПИСАНИЕ ДЕЙСТВИЯ";
	[Group( "Метка" ), Property] public Vector3 LabelOffset { get; set; } = new Vector3( 0, 0, 20 );

	[Group( "Наведение" ), Property, Range( 1f, 1.15f )] public float HoverScale { get; set; } = 1.03f;
	[Group( "Наведение" ), Property] public float HoverLerpSpeed { get; set; } = 10f;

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

	private Vector3 _baseScale;
	private bool _isHovered;
	private float _hoverWeight;

	private static GameObject _activeCameraTarget;
	private static float _activeLerpSpeed = 5.0f;

	protected override void OnStart()
	{
		_baseScale = LocalScale;
	}

	protected override void OnUpdate()
	{
		var target = _isHovered ? 1f : 0f;
		if ( !MathF.Abs( _hoverWeight - target ).AlmostEqual( 0f, 0.0005f ) )
		{
			_hoverWeight = _hoverWeight.LerpTo( target, Time.Delta * HoverLerpSpeed );

			if ( MathF.Abs( _hoverWeight - target ) < 0.001f )
				_hoverWeight = target;

			LocalScale = Vector3.Lerp( _baseScale, _baseScale * HoverScale, _hoverWeight );
		}

		if ( _activeCameraTarget.IsValid() && _activeCameraTarget == CameraTarget && Scene.Camera.IsValid() )
		{
			var cam = Scene.Camera.GameObject;
			cam.WorldPosition = Vector3.Lerp( cam.WorldPosition, _activeCameraTarget.WorldPosition, Time.Delta * _activeLerpSpeed );
			cam.WorldRotation = Rotation.Slerp( cam.WorldRotation, _activeCameraTarget.WorldRotation, Time.Delta * _activeLerpSpeed );
		}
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