using Sandbox;
using System;
using System.Collections.Generic;

public class RadioTrack
{
	[Property] public SoundEvent Sound { get; set; }
	[Property] public string TrackName { get; set; } = "Неизвестный трек";
	[Property] public string Frequency { get; set; } = "98.4 FM";
}

public sealed class MenuRadio : Component
{
	[Group( "Плейлист" ), Property] public List<RadioTrack> Tracks { get; set; } = new();
	[Group( "Плейлист" ), Property] public SoundEvent SwitchSound { get; set; }
	[Group( "Плейлист" ), Property] public bool PlayOnStart { get; set; } = true;
	[Group( "Плейлист" ), Property] public bool Shuffle { get; set; } = false;
	[Group( "Плейлист" ), Property] public bool TurnOffAfterLastTrack { get; set; } = true;
	[Group( "Плейлист" ), Property] public bool AllowRightClickPowerToggle { get; set; } = true;
	[Group( "Плейлист" ), Property, Range( 0f, 1.5f )] public float Volume { get; set; } = 0.8f;

	[Group( "Подсветка шкалы" ), Property] public bool EnableDialLight { get; set; } = true;
	[Group( "Подсветка шкалы" ), Property, ShowIf( nameof( EnableDialLight ), true )] public Vector3 DialLightOffset { get; set; } = new Vector3( 14, 0, 12 );
	[Group( "Подсветка шкалы" ), Property, ShowIf( nameof( EnableDialLight ), true )] public Color DialLightColor { get; set; } = Color.FromBytes( 255, 165, 60 );
	[Group( "Подсветка шкалы" ), Property, ShowIf( nameof( EnableDialLight ), true )] public float DialLightRadius { get; set; } = 28f;
	[Group( "Подсветка шкалы" ), Property, Range( 0.1f, 3f ), ShowIf( nameof( EnableDialLight ), true )] public float DialLightIntensity { get; set; } = 0.7f;
	[Group( "Подсветка шкалы" ), Property, ShowIf( nameof( EnableDialLight ), true )] public float FlickerSpeed { get; set; } = 12f;
	[Group( "Подсветка шкалы" ), Property, Range( 0f, 0.5f ), ShowIf( nameof( EnableDialLight ), true )] public float FlickerAmount { get; set; } = 0.15f;

	[Group( "Помехи и удар" ), Property] public bool EnableGlitches { get; set; } = true;
	[Group( "Помехи и удар" ), Property, ShowIf( nameof( EnableGlitches ), true )] public float GlitchMinTime { get; set; } = 25f;
	[Group( "Помехи и удар" ), Property, ShowIf( nameof( EnableGlitches ), true )] public float GlitchMaxTime { get; set; } = 60f;
	[Group( "Помехи и удар" ), Property, ShowIf( nameof( EnableGlitches ), true )] public SoundEvent StaticSound { get; set; }
	[Group( "Помехи и удар" ), Property, ShowIf( nameof( EnableGlitches ), true )] public SoundEvent SlapSound { get; set; }
	[Group( "Помехи и удар" ), Property, ShowIf( nameof( EnableGlitches ), true )] public float ShakeStrength { get; set; } = 1.5f;

	private MenuInteractable _interactable;
	private PointLight _dialLight;
	private SoundHandle _currentHandle;
	private SoundHandle _staticHandle;

	private int _currentIndex = -1;
	private bool _isPlaying;
	private bool _isGlitching;
	private float _nextGlitchTimer;
	private float _shakeTimer;

	private Vector3 _baseLocalPos;
	private Rotation _baseLocalRot;

	protected override void OnStart()
	{
		_baseLocalPos = LocalPosition;
		_baseLocalRot = LocalRotation;
		_interactable = Components.Get<MenuInteractable>();

		if ( EnableDialLight )
		{
			var lightObj = new GameObject( true, "RadioDialLight" );
			lightObj.SetParent( GameObject, false );
			lightObj.LocalPosition = DialLightOffset;

			_dialLight = lightObj.Components.Create<PointLight>();
			_dialLight.Radius = DialLightRadius;
			_dialLight.Shadows = false;
			_dialLight.Enabled = false;
		}

		ResetGlitchTimer();

		if ( PlayOnStart && Tracks.Count > 0 )
		{
			NextTrack( playSwitchSound: false );
		}
		else
		{
			UpdateLabel();
		}
	}

	protected override void OnUpdate()
	{
		UpdateShake();
		UpdateDialLight();
		HandleRightClickPower();

		if ( !_isPlaying || Tracks.Count == 0 )
			return;

		// Таймер случайных помех
		if ( EnableGlitches && !_isGlitching )
		{
			_nextGlitchTimer -= Time.Delta;
			if ( _nextGlitchTimer <= 0f )
				StartGlitch();
		}

		// Обновляем позицию, громкость и «заедание» звука при помехах
		if ( _currentHandle.IsValid() )
		{
			_currentHandle.Position = WorldPosition;

			if ( _isGlitching )
			{
				var stutter = 0.5f + 0.5f * MathF.Sin( Time.Now * 37f ) * MathF.Cos( Time.Now * 19f );
				_currentHandle.Volume = Volume * (0.2f + 0.45f * stutter);
				_currentHandle.Pitch = 0.94f + 0.1f * MathF.Sin( Time.Now * 23f );
			}
			else
			{
				_currentHandle.Volume = Volume;
				_currentHandle.Pitch = 1f;
			}
		}

		if ( _staticHandle.IsValid() )
		{
			_staticHandle.Position = WorldPosition;
		}

		// Трек закончился — включаем следующий
		if ( !_currentHandle.IsValid() || !_currentHandle.IsPlaying )
		{
			NextTrack( playSwitchSound: false );
		}
	}

	private void HandleRightClickPower()
	{
		if ( !AllowRightClickPowerToggle || !Input.Pressed( "attack2" ) )
			return;

		var cam = Scene.Camera;
		if ( !cam.IsValid() )
			return;

		var ray = cam.ScreenPixelToRay( Mouse.Position );
		var tr = Scene.Trace.Ray( ray, 1000f ).Run();

		if ( tr.Hit && tr.GameObject.IsValid() &&
			(tr.GameObject == GameObject || tr.GameObject.IsDescendant( GameObject )) )
		{
			TogglePower();
		}
	}

	/// <summary>
	/// Главный метод для ЛКМ (привязывай его в MenuInteractable -> On Clicked):
	/// если выключено — включает; если шипит — бьём и чиним;
	/// если работает — листает станцию (а после последнего трека выключает).
	/// </summary>
	public void OnRadioClicked()
	{
		if ( !_isPlaying )
		{
			_currentIndex = -1;
			NextTrack( playSwitchSound: true );
			return;
		}

		if ( _isGlitching )
		{
			SlapToFix();
			return;
		}

		if ( TurnOffAfterLastTrack && !Shuffle && _currentIndex >= Tracks.Count - 1 )
		{
			TogglePower();
			return;
		}

		NextTrack( playSwitchSound: true );
	}

	/// <summary>
	/// Постучать по корпусу: тряска + звук удара + чистый сигнал
	/// </summary>
	public void SlapToFix()
	{
		_isGlitching = false;
		_shakeTimer = 0.25f;
		ResetGlitchTimer();

		StopStatic();

		if ( SlapSound is not null )
			Sound.Play( SlapSound, WorldPosition );

		if ( _currentHandle.IsValid() )
		{
			_currentHandle.Volume = Volume;
			_currentHandle.Pitch = 1f;
		}

		UpdateLabel();
	}

	public void NextTrack( bool playSwitchSound = true )
	{
		if ( Tracks.Count == 0 )
			return;

		StopCurrent();
		StopStatic();
		_isGlitching = false;
		ResetGlitchTimer();

		if ( playSwitchSound && SwitchSound is not null )
			Sound.Play( SwitchSound, WorldPosition );

		if ( Shuffle && Tracks.Count > 1 )
		{
			int next;
			do { next = Game.Random.Int( 0, Tracks.Count - 1 ); }
			while ( next == _currentIndex );
			_currentIndex = next;
		}
		else
		{
			_currentIndex = (_currentIndex + 1) % Tracks.Count;
		}

		var track = Tracks[_currentIndex];
		if ( track?.Sound is null )
			return;

		_currentHandle = Sound.Play( track.Sound, WorldPosition );
		if ( _currentHandle.IsValid() )
			_currentHandle.Volume = Volume;

		_isPlaying = true;
		UpdateLabel();
	}

	public void TogglePower()
	{
		if ( _isPlaying )
		{
			_isPlaying = false;
			_isGlitching = false;
			_currentIndex = -1;
			StopCurrent();
			StopStatic();

			if ( SwitchSound is not null )
				Sound.Play( SwitchSound, WorldPosition );

			UpdateLabel();
		}
		else
		{
			_currentIndex = -1;
			NextTrack( playSwitchSound: true );
		}
	}

	private void StartGlitch()
	{
		_isGlitching = true;

		if ( StaticSound is not null )
		{
			_staticHandle = Sound.Play( StaticSound, WorldPosition );
			if ( _staticHandle.IsValid() )
				_staticHandle.Volume = Volume * 0.6f;
		}

		UpdateLabel();
	}

	private void UpdateDialLight()
	{
		if ( !_dialLight.IsValid() )
			return;

		if ( !_isPlaying )
		{
			_dialLight.Enabled = false;
			return;
		}

		_dialLight.Enabled = true;
		_dialLight.Radius = DialLightRadius;
		_dialLight.LocalPosition = DialLightOffset;

		float flicker;
		if ( _isGlitching )
		{
			// Резкое мигание при помехах
			flicker = MathF.Sin( Time.Now * 45f ) > 0.15f ? 1.1f : 0.15f;
		}
		else
		{
			// Мягкое тёплое дыхание лампочки
			float wave = MathF.Sin( Time.Now * FlickerSpeed ) * 0.6f + MathF.Sin( Time.Now * FlickerSpeed * 2.3f ) * 0.4f;
			flicker = 1f + wave * FlickerAmount;
		}

		float mult = MathF.Max( 0f, DialLightIntensity * flicker );
		_dialLight.LightColor = new Color(
			DialLightColor.r * mult,
			DialLightColor.g * mult,
			DialLightColor.b * mult,
			1f
		);
	}

	private void UpdateShake()
	{
		if ( _shakeTimer > 0f )
		{
			_shakeTimer -= Time.Delta;
			float damper = MathF.Max( 0f, _shakeTimer / 0.25f );

			LocalPosition = _baseLocalPos + Vector3.Random * (ShakeStrength * damper);
			LocalRotation = _baseLocalRot * Rotation.From(
				Game.Random.Float( -3f, 3f ) * damper,
				Game.Random.Float( -3f, 3f ) * damper,
				Game.Random.Float( -4f, 4f ) * damper
			);

			if ( _shakeTimer <= 0f )
			{
				LocalPosition = _baseLocalPos;
				LocalRotation = _baseLocalRot;
			}
		}
	}

	private void UpdateLabel()
	{
		if ( !_interactable.IsValid() )
			return;

		if ( !_isPlaying || _currentIndex < 0 || _currentIndex >= Tracks.Count )
		{
			_interactable.Subtitle = "ПИТАНИЕ ОТКЛЮЧЕНО";
			return;
		}

		var track = Tracks[_currentIndex];
		_interactable.Subtitle = _isGlitching
			? $"{track.Frequency} • ПОМЕХИ (УДАРИТЬ)"
			: $"{track.Frequency} • {track.TrackName}";
	}

	private void ResetGlitchTimer()
	{
		_nextGlitchTimer = Game.Random.Float( MathF.Min( GlitchMinTime, GlitchMaxTime ), MathF.Max( GlitchMinTime, GlitchMaxTime ) );
	}

	private void StopCurrent()
	{
		if ( _currentHandle.IsValid() )
		{
			_currentHandle.Stop();
			_currentHandle = null;
		}
	}

	private void StopStatic()
	{
		if ( _staticHandle.IsValid() )
		{
			_staticHandle.Stop();
			_staticHandle = null;
		}
	}

	protected override void OnDisabled()
	{
		StopCurrent();
		StopStatic();
	}

	protected override void OnDestroy()
	{
		StopCurrent();
		StopStatic();
	}
}