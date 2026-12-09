using Sandbox;
using System;
using System.Collections.Generic;

public enum IntroSlideType
{
	Disclaimer, // Предупреждение для эпилептиков + 18+ / осознанная аудитория
	DualLogo,   // Два логотипа рядом с разделителем
	Credit,     // Имена и роли (поддерживает 1 или 2 человека на слайде)
	Quote       // Цитата по центру + автор снизу
}

public class IntroSlide
{
	[Property] public IntroSlideType Type { get; set; } = IntroSlideType.Credit;
	[Property] public float StartTime { get; set; } = 0f;
	[Property] public float EndTime { get; set; } = 5f;
	[Property] public float FadeDuration { get; set; } = 0.9f;

	[Property, ShowIf( nameof( Type ), IntroSlideType.DualLogo )]
	public string LogoPath1 { get; set; } = "ui/logo_1.png";

	[Property, ShowIf( nameof( Type ), IntroSlideType.DualLogo )]
	public string LogoPath2 { get; set; } = "ui/logo_2.png";

	[Property] public string MainText { get; set; } = "";
	[Property] public string SubText { get; set; } = "";

	[Property, ShowIf( nameof( Type ), IntroSlideType.Credit )]
	public string SecondMainText { get; set; } = "";

	[Property, ShowIf( nameof( Type ), IntroSlideType.Credit )]
	public string SecondSubText { get; set; } = "";

	public float GetFadeIn( float time )
	{
		if ( time <= StartTime )
			return 0f;

		float fade = MathF.Max( 0.05f, FadeDuration );
		float t = Math.Clamp( (time - StartTime) / fade, 0f, 1f );
		return EaseOutCubic( t );
	}

	public float GetFadeOut( float time )
	{
		if ( time >= EndTime )
			return 0f;

		float fade = MathF.Max( 0.05f, FadeDuration );
		float t = Math.Clamp( (EndTime - time) / fade, 0f, 1f );
		return EaseInOutSine( t );
	}

	public float GetAlpha( float time )
	{
		if ( time < StartTime || time > EndTime )
			return 0f;

		return MathF.Min( GetFadeIn( time ), GetFadeOut( time ) );
	}

	public float GetProgress( float time )
	{
		float len = MathF.Max( 0.01f, EndTime - StartTime );
		return Math.Clamp( (time - StartTime) / len, 0f, 1f );
	}

	/// <summary>
	/// Плавный вертикальный сдвиг в пикселях: мягкий выход снизу вверх и лёгкий уход вверх при затухании.
	/// </summary>
	public float GetVerticalOffset( float time, float enterPixels = 16f, float exitPixels = 8f )
	{
		float enter = (1f - GetFadeIn( time )) * enterPixels;
		float exit = -(1f - GetFadeOut( time )) * exitPixels;
		return enter + exit;
	}

	public static float EaseOutCubic( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		float inv = 1f - x;
		return 1f - inv * inv * inv;
	}

	public static float EaseInOutSine( float x )
	{
		x = Math.Clamp( x, 0f, 1f );
		return -(MathF.Cos( MathF.PI * x ) - 1f) * 0.5f;
	}
}

public sealed class IntroSequenceController : Component
{
	[Group( "Тайминг" ), Property] public float BlackScreenDuration { get; set; } = 29.0f;
	[Group( "Тайминг" ), Property] public float BlackFadeOutTime { get; set; } = 2.5f;
	[Group( "Тайминг" ), Property] public float TotalIntroDuration { get; set; } = 0f; // 0 = не грузить меню автоматически по таймеру

	[Group( "Музыка" ), Property] public SoundEvent IntroTrack { get; set; }
	[Group( "Музыка" ), Property] public float TrackStartTime { get; set; } = 13.0f;
	[Group( "Музыка" ), Property] public float TrackFadeInDuration { get; set; } = 3.5f;
	[Group( "Музыка" ), Property, Range( 0f, 1.5f )] public float TrackVolume { get; set; } = 1.0f;

	[Group( "Переход в меню" ), Property] public SceneFile MenuScene { get; set; }
	[Group( "Переход в меню" ), Property] public bool AllowSkip { get; set; } = true;
	[Group( "Переход в меню" ), Property] public float SkipFadeDuration { get; set; } = 0.7f;

	[Group( "Слайды" ), Property] public bool UseDefaultPresetIfEmpty { get; set; } = true;
	[Group( "Слайды" ), Property] public List<IntroSlide> Slides { get; set; } = new();

	[Group( "Отладка" ), Property, ReadOnly] public float CurrentTime { get; private set; }
	[Group( "Отладка" ), Property, ReadOnly] public float BlackScreenAlpha { get; private set; } = 1f;
	[Group( "Отладка" ), Property, ReadOnly] public bool ShowSkipHint { get; private set; }
	[Group( "Отладка" ), Property, ReadOnly] public float SkipHintAlpha { get; private set; }

	private SoundHandle _musicHandle;
	private bool _musicStarted;
	private bool _isExiting;
	private float _exitTimer;
	private float _skipHintTimer;

	protected override void OnStart()
	{
		Mouse.Visibility = MouseVisibility.Hidden;
		CurrentTime = 0f;
		BlackScreenAlpha = 1f;
		SkipHintAlpha = 0f;
		_musicStarted = false;

		if ( UseDefaultPresetIfEmpty && Slides.Count == 0 )
		{
			BuildDefaultSlides();
		}
	}

	private void BuildDefaultSlides()
	{
		Slides = new List<IntroSlide>
		{
			// 0.5 – 6.2 сек: Дисклеймер (эпилепсия + осознанная аудитория)
			new IntroSlide
			{
				Type = IntroSlideType.Disclaimer,
				StartTime = 0.5f,
				EndTime = 6.2f,
				FadeDuration = 1.0f,
				MainText = "PHOTOSENSITIVITY & CONTENT WARNING",
				SubText = "This game contains flashing lights and intense visual effects that may trigger seizures in people with photosensitive epilepsy.\n\nIntended for mature, conscious audiences. Contains dark themes, psychological tension, and depictions of conflict."
			},

			// 6.8 – 11.8 сек: Два логотипа рядом
			new IntroSlide
			{
				Type = IntroSlideType.DualLogo,
				StartTime = 6.8f,
				EndTime = 11.8f,
				FadeDuration = 1.0f,
				LogoPath1 = "ui/logo_1.png",
				LogoPath2 = "ui/logo_2.png",
				SubText = "PRESENTS"
			},

			// 12.4 – 16.6 сек: Основные разработчики (на 13.0 сек плавно входит трек)
			new IntroSlide
			{
				Type = IntroSlideType.Credit,
				StartTime = 12.4f,
				EndTime = 16.6f,
				FadeDuration = 0.9f,
				SubText = "LEAD DEVELOPER & CREATOR",
				MainText = "VERONIKA SOROKINA",
				SecondSubText = "DEVELOPER",
				SecondMainText = "ALEXANDER VI"
			},

			// 17.2 – 21.0 сек: Сценарий, помощь в разработке и идеи
			new IntroSlide
			{
				Type = IntroSlideType.Credit,
				StartTime = 17.2f,
				EndTime = 21.0f,
				FadeDuration = 0.9f,
				SubText = "QA TESTING & NARRATIVE ASSISTANCE",
				MainText = "ADRENALINE",
				SecondSubText = "DEVELOPMENT SUPPORT & CONCEPT IDEAS",
				SecondMainText = "DELID"
			},

			// 21.6 – 25.0 сек: Тестеры и идеи
			new IntroSlide
			{
				Type = IntroSlideType.Credit,
				StartTime = 21.6f,
				EndTime = 25.0f,
				FadeDuration = 0.9f,
				SubText = "QA TESTER & CONCEPT IDEAS",
				MainText = "SIXFEETDEEP",
				SecondSubText = "QA TESTER",
				SecondMainText = "GUYA"
			},

			// 25.6 – 31.8 сек: Цитата поверх открывающегося 3D-интро
			new IntroSlide
			{
				Type = IntroSlideType.Quote,
				StartTime = 25.6f,
				EndTime = 31.8f,
				FadeDuration = 1.5f,
				MainText = "«Первый разлом открылся в Токио в 2014 году, будто пробоина в ткани реальности, разрывая земную кору и время..»",
				SubText = "Нарратор"
			}
		};
	}

	protected override void OnUpdate()
	{
		Mouse.Visibility = MouseVisibility.Hidden;

		if ( _isExiting )
		{
			UpdateExitFade();
			return;
		}

		CurrentTime += Time.Delta;
		UpdateMusic();

		// Плавное открытие 3D-сцены после BlackScreenDuration
		if ( CurrentTime <= BlackScreenDuration )
		{
			BlackScreenAlpha = 1f;
		}
		else
		{
			float t = (CurrentTime - BlackScreenDuration) / MathF.Max( 0.05f, BlackFadeOutTime );
			BlackScreenAlpha = 1f - IntroSlide.EaseInOutSine( t );
		}

		if ( TotalIntroDuration > 0f && CurrentTime >= TotalIntroDuration )
		{
			FinishIntro();
			return;
		}

		HandleSkipInput();
	}

	private void UpdateMusic()
	{
		if ( IntroTrack is null )
			return;

if ( !_musicStarted && CurrentTime >= TrackStartTime )
		{
			_musicStarted = true;
			_musicHandle = Sound.Play( IntroTrack );
			if ( _musicHandle.IsValid() )
			{
				_musicHandle.ListenLocal = true;
				_musicHandle.Volume = TrackFadeInDuration > 0.05f ? 0f : TrackVolume;
			}
		}

		if ( _musicStarted && _musicHandle.IsValid() )
		{
			float elapsed = CurrentTime - TrackStartTime;
			float fade = TrackFadeInDuration > 0.05f
				? IntroSlide.EaseInOutSine( elapsed / TrackFadeInDuration )
				: 1f;

			_musicHandle.Volume = TrackVolume * fade;
		}
	}

	private void HandleSkipInput()
	{
		if ( !AllowSkip )
		{
			SkipHintAlpha = 0f;
			return;
		}

		if ( _skipHintTimer > 0f )
		{
			_skipHintTimer -= Time.Delta;
			if ( _skipHintTimer <= 0f )
				ShowSkipHint = false;
		}

		if ( Input.Pressed( "Jump" ) || Input.Pressed( "attack1" ) )
		{
			if ( ShowSkipHint )
			{
				FinishIntro();
			}
			else
			{
				ShowSkipHint = true;
				_skipHintTimer = 3.5f;
			}
		}

		float targetHintAlpha = ShowSkipHint ? 1f : 0f;
		SkipHintAlpha = MathX.Lerp( SkipHintAlpha, targetHintAlpha, Math.Clamp( Time.Delta * 7f, 0f, 1f ) );
		if ( SkipHintAlpha < 0.005f )
			SkipHintAlpha = 0f;
	}

	public void FinishIntro()
	{
		if ( _isExiting )
			return;

		_isExiting = true;
		_exitTimer = 0f;
	}

	private void UpdateExitFade()
	{
		_exitTimer += Time.Delta;
		float raw = Math.Clamp( _exitTimer / MathF.Max( 0.05f, SkipFadeDuration ), 0f, 1f );
		float p = IntroSlide.EaseInOutSine( raw );

		BlackScreenAlpha = MathF.Max( BlackScreenAlpha, p );
		SkipHintAlpha = MathF.Max( 0f, SkipHintAlpha * (1f - p) );

		if ( _musicHandle.IsValid() )
		{
			_musicHandle.Volume = TrackVolume * (1f - p);
		}

		if ( raw >= 1f )
		{
			StopMusic();
			if ( MenuScene is not null )
			{
				Scene.Load( MenuScene );
			}
		}
	}

	private void StopMusic()
	{
		if ( _musicHandle.IsValid() )
		{
			_musicHandle.Stop();
			_musicHandle = null;
		}
	}

	protected override void OnDestroy()
	{
		StopMusic();
		Mouse.Visibility = MouseVisibility.Visible;
	}
}
