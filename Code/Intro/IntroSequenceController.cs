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

	public float GetAlpha( float time )
	{
		if ( time < StartTime || time > EndTime )
			return 0f;

		float fade = MathF.Max( 0.05f, FadeDuration );
		float fadeIn = Math.Clamp( (time - StartTime) / fade, 0f, 1f );
		float fadeOut = Math.Clamp( (EndTime - time) / fade, 0f, 1f );

		return MathF.Min( fadeIn, fadeOut );
	}

	public float GetProgress( float time )
	{
		float len = MathF.Max( 0.01f, EndTime - StartTime );
		return Math.Clamp( (time - StartTime) / len, 0f, 1f );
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
				FadeDuration = 0.9f,
				MainText = "PHOTOSENSITIVITY & CONTENT WARNING",
				SubText = "This game contains flashing lights and intense visual effects that may trigger seizures in people with photosensitive epilepsy.\n\nIntended for mature, conscious audiences. Contains dark themes, psychological tension, and depictions of conflict."
			},

			// 6.8 – 11.8 сек: Два логотипа рядом
			new IntroSlide
			{
				Type = IntroSlideType.DualLogo,
				StartTime = 6.8f,
				EndTime = 11.8f,
				FadeDuration = 0.9f,
				LogoPath1 = "ui/logo_1.png",
				LogoPath2 = "ui/logo_2.png",
				SubText = "PRESENTS"
			},

			// 12.4 – 16.6 сек: Основные разработчики (здесь же на 13.0 сек начинает плавно входить трек)
			new IntroSlide
			{
				Type = IntroSlideType.Credit,
				StartTime = 12.4f,
				EndTime = 16.6f,
				FadeDuration = 0.85f,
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
				FadeDuration = 0.85f,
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
				FadeDuration = 0.85f,
				SubText = "QA TESTER & CONCEPT IDEAS",
				MainText = "SIXFEETDEEP",
				SecondSubText = "QA TESTER",
				SecondMainText = "GUYA"
			},

			// 25.6 – 31.8 сек: Цитата, которая плавно растворяется поверх открывающегося 3D-интро
			new IntroSlide
			{
				Type = IntroSlideType.Quote,
				StartTime = 25.6f,
				EndTime = 31.8f,
				FadeDuration = 1.4f,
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

		// Держим чёрный экран до BlackScreenDuration, затем плавно открываем 3D-синематик
		if ( CurrentTime <= BlackScreenDuration )
		{
			BlackScreenAlpha = 1f;
		}
		else
		{
			float t = (CurrentTime - BlackScreenDuration) / MathF.Max( 0.05f, BlackFadeOutTime );
			BlackScreenAlpha = 1f - Math.Clamp( t, 0f, 1f );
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
				_musicHandle.Volume = TrackFadeInDuration > 0.05f ? 0f : TrackVolume;
			}
		}

		if ( _musicStarted && _musicHandle.IsValid() )
		{
			float elapsed = CurrentTime - TrackStartTime;
			float fade = TrackFadeInDuration > 0.05f
				? Math.Clamp( elapsed / TrackFadeInDuration, 0f, 1f )
				: 1f;

			_musicHandle.Volume = TrackVolume * fade;
		}
	}

	private void HandleSkipInput()
	{
		if ( !AllowSkip )
			return;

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
		float p = Math.Clamp( _exitTimer / MathF.Max( 0.05f, SkipFadeDuration ), 0f, 1f );

		BlackScreenAlpha = MathF.Max( BlackScreenAlpha, p );

		if ( _musicHandle.IsValid() )
		{
			_musicHandle.Volume = TrackVolume * (1f - p);
		}

		if ( p >= 1f )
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