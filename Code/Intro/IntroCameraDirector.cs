using Sandbox;
using System;
using System.Collections.Generic;

public enum CameraEaseType
{
	Linear,
	SmoothStep,
	EaseOutCubic,
	EaseInOutSine,
	EaseInCubic,
	EaseInOutCubic,
	EaseOutExpo
}

public class IntroCameraShot
{
	[Property] public string Name { get; set; } = "Shot";
	[Property] public float StartTime { get; set; } = 28.0f;
	[Property] public float EndTime { get; set; } = 36.0f;

	[Group( "Траектория" ), Property] public GameObject StartPoint { get; set; }
	[Group( "Траектория" ), Property] public GameObject MidPoint { get; set; } // Опционально: задаёт плавную дугу (кривая Безье)
	[Group( "Траектория" ), Property] public GameObject EndPoint { get; set; }
	[Group( "Траектория" ), Property] public CameraEaseType Ease { get; set; } = CameraEaseType.EaseInOutSine;

	[Group( "Наведение" ), Property] public GameObject LookAtTarget { get; set; }
	[Group( "Наведение" ), Property] public Vector3 StartLookAtOffset { get; set; } = Vector3.Zero;
	[Group( "Наведение" ), Property] public Vector3 EndLookAtOffset { get; set; } = Vector3.Zero;
	[Group( "Наведение" ), Property, Range( 0f, 1f )] public float StartLookAtWeight { get; set; } = 1f;
	[Group( "Наведение" ), Property, Range( 0f, 1f )] public float EndLookAtWeight { get; set; } = 1f;
	[Group( "Наведение" ), Property] public bool UseKeyframeUpVector { get; set; } = false;

	[Group( "Плавность" ), Property, Range( 0f, 25f )] public float PositionSmoothing { get; set; } = 0f;
	[Group( "Плавность" ), Property, Range( 0f, 25f )] public float RotationSmoothing { get; set; } = 8f;

	[Group( "Оптика" ), Property, Range( 15f, 110f )] public float StartFov { get; set; } = 50f;
	[Group( "Оптика" ), Property, Range( 15f, 110f )] public float EndFov { get; set; } = 44f;
	[Group( "Оптика" ), Property, Range( -25f, 25f )] public float StartRoll { get; set; } = 0f;
	[Group( "Оптика" ), Property, Range( -25f, 25f )] public float EndRoll { get; set; } = 0f;

	[Group( "Живая камера" ), Property, Range( 0f, 3f )] public float HandheldIntensity { get; set; } = 0.25f;
	[Group( "Живая камера" ), Property, Range( 0.1f, 5f )] public float HandheldSpeed { get; set; } = 0.85f;
	[Group( "Живая камера" ), Property, Range( 0f, 5f )] public float HandheldPositionDrift { get; set; } = 0.35f;
}

public sealed class IntroCameraDirector : Component
{
	[Property] public IntroSequenceController IntroController { get; set; }
	[Property] public CameraComponent TargetCamera { get; set; }
	[Property] public List<IntroCameraShot> Shots { get; set; } = new();
	[Group( "Отладка" ), Property] public bool DrawShotGizmos { get; set; } = true;

	private float _fallbackTime;
	private IntroCameraShot _lastShot;
	private Vector3 _smoothedPos;
	private Rotation _smoothedRot;
	private Vector3 _prevUp = Vector3.Up;

	// Импульсная тряска (например, в момент разрыва неба)
	private float _impulseIntensity;
	private float _impulseDuration;
	private float _impulseElapsed;

	public void TriggerImpulseShake( float intensity = 2.0f, float duration = 0.8f )
	{
		_impulseIntensity = MathF.Max( _impulseIntensity, intensity );
		_impulseDuration = MathF.Max( 0.05f, duration );
		_impulseElapsed = 0f;
	}

	protected override void OnUpdate()
	{
		var cam = TargetCamera ?? Components.Get<CameraComponent>();
		if ( cam is null || !cam.IsValid() || Shots is null || Shots.Count == 0 )
			return;

		float dt = MathF.Min( Time.Delta, 0.1f );

		float time;
		if ( IntroController.IsValid() )
		{
			time = IntroController.CurrentTime;
		}
		else
		{
			_fallbackTime += dt;
			time = _fallbackTime;
		}

		IntroCameraShot activeShot = FindActiveShot( time );
		if ( activeShot is null || !activeShot.StartPoint.IsValid() )
			return;

		bool shotChanged = activeShot != _lastShot;

		float duration = MathF.Max( 0.01f, activeShot.EndTime - activeShot.StartTime );
		float rawT = Math.Clamp( (time - activeShot.StartTime) / duration, 0f, 1f );
		float t = EvaluateEase( rawT, activeShot.Ease );

		// 1. Целевая позиция (прямая или квадратичная кривая Безье через MidPoint)
		Vector3 targetPos = EvaluatePosition( activeShot, t );

		// 2. Опорный поворот по ключам StartPoint -> EndPoint
		Rotation keyframeRot = activeShot.EndPoint.IsValid()
			? Rotation.Slerp( activeShot.StartPoint.WorldRotation, activeShot.EndPoint.WorldRotation, t )
			: activeShot.StartPoint.WorldRotation;

		if ( shotChanged )
		{
			_prevUp = activeShot.UseKeyframeUpVector ? keyframeRot.Up : Vector3.Up;
		}

		// 3. Поворот с защитой от переворота в зените (при взгляде вверх на разлом)
		Rotation targetRot = keyframeRot;
		if ( activeShot.LookAtTarget.IsValid() )
		{
			Vector3 offset = Vector3.Lerp( activeShot.StartLookAtOffset, activeShot.EndLookAtOffset, t );
			Vector3 lookPos = activeShot.LookAtTarget.WorldPosition + offset;
			Vector3 dir = lookPos - targetPos;

			Vector3 refUp = activeShot.UseKeyframeUpVector ? keyframeRot.Up : Vector3.Up;
			Rotation lookRot = BuildStableLookAt( dir, refUp, keyframeRot );

			float lookWeight = Math.Clamp( MathX.Lerp( activeShot.StartLookAtWeight, activeShot.EndLookAtWeight, t ), 0f, 1f );
			if ( lookWeight >= 0.999f )
				targetRot = lookRot;
			else if ( lookWeight > 0.001f )
				targetRot = Rotation.Slerp( keyframeRot, lookRot, lookWeight );
		}

		// Обновляем опорный Up для плавного параллельного переноса на следующем кадре
		_prevUp = targetRot.Up;

		// 4. Киношное сглаживание (сбрасывается на склейке шотов без рывков)
		if ( shotChanged )
		{
			_smoothedPos = targetPos;
			_smoothedRot = targetRot;
			_lastShot = activeShot;
		}
		else
		{
			_smoothedPos = activeShot.PositionSmoothing > 0.01f
				? Vector3.Lerp( _smoothedPos, targetPos, 1f - MathF.Exp( -activeShot.PositionSmoothing * dt ) )
				: targetPos;

			_smoothedRot = activeShot.RotationSmoothing > 0.01f
				? Rotation.Slerp( _smoothedRot, targetRot, 1f - MathF.Exp( -activeShot.RotationSmoothing * dt ) )
				: targetRot;
		}

		// 5. Локальный крен + органическое "дыхание" камеры + импульсная тряска
		float roll = MathX.Lerp( activeShot.StartRoll, activeShot.EndRoll, t );
		float shakePitch = 0f;
		float shakeYaw = 0f;
		float shakeRoll = 0f;
		Vector3 localPosDrift = Vector3.Zero;

		if ( activeShot.HandheldIntensity > 0.001f )
		{
			float s = time * activeShot.HandheldSpeed;
			float amp = activeShot.HandheldIntensity;

			shakePitch = (MathF.Sin( s * 1.13f ) * 0.55f + MathF.Sin( s * 2.47f + 1.3f ) * 0.30f + MathF.Sin( s * 4.19f ) * 0.15f) * amp;
			shakeYaw   = (MathF.Cos( s * 0.97f + 0.7f ) * 0.55f + MathF.Sin( s * 2.11f ) * 0.30f + MathF.Cos( s * 3.73f ) * 0.15f) * amp;
			shakeRoll  = (MathF.Sin( s * 0.79f + 2.1f ) * 0.65f + MathF.Cos( s * 1.83f ) * 0.35f) * amp * 0.45f;

			if ( activeShot.HandheldPositionDrift > 0.001f )
			{
				float drift = activeShot.HandheldPositionDrift * amp;
				localPosDrift = new Vector3(
					0f,
					(MathF.Sin( s * 0.89f ) * 0.6f + MathF.Cos( s * 1.93f ) * 0.4f) * drift,
					(MathF.Cos( s * 1.07f ) * 0.6f + MathF.Sin( s * 2.29f ) * 0.4f) * drift
				);
			}
		}

		if ( _impulseIntensity > 0.001f )
		{
			_impulseElapsed += dt;
			float norm = Math.Clamp( _impulseElapsed / _impulseDuration, 0f, 1f );
			float decay = (1f - norm) * (1f - norm);
			float imp = _impulseIntensity * decay;

			shakePitch += MathF.Sin( time * 47.0f ) * imp;
			shakeYaw   += MathF.Cos( time * 53.0f + 1.1f ) * imp;
			shakeRoll  += MathF.Sin( time * 39.0f + 2.4f ) * imp * 0.7f;

			if ( norm >= 1f )
				_impulseIntensity = 0f;
		}

		// Умножение кватернионов в локальном пространстве камеры — никакой блокировки кардана
		Rotation localAdditive = new Angles( shakePitch, shakeYaw, roll + shakeRoll ).ToRotation();
		Rotation finalRot = _smoothedRot * localAdditive;
		Vector3 finalPos = _smoothedPos + _smoothedRot * localPosDrift;

		cam.WorldPosition = finalPos;
		cam.WorldRotation = finalRot;
		cam.FieldOfView = MathX.Lerp( activeShot.StartFov, activeShot.EndFov, t );
	}

	private Rotation BuildStableLookAt( Vector3 forward, Vector3 preferredUp, Rotation fallback )
	{
		if ( forward.LengthSquared < 0.000001f )
			return fallback;

		Vector3 fwd = forward.Normal;
		Vector3 refUp = preferredUp.LengthSquared > 0.0001f ? preferredUp.Normal : Vector3.Up;

		// Проецируем Up предыдущего кадра на плоскость, перпендикулярную взгляду (Parallel Transport)
		Vector3 transportUp = _prevUp - fwd * Vector3.Dot( _prevUp, fwd );
		if ( transportUp.LengthSquared < 0.0001f )
		{
			transportUp = fallback.Up - fwd * Vector3.Dot( fallback.Up, fwd );
			if ( transportUp.LengthSquared < 0.0001f )
				transportUp = fallback.Right;
		}
		transportUp = transportUp.Normal;

		// Пока угол к зениту спокойный — держим ровный горизонт;
		// при взгляде почти вертикально вверх плавно переходим на transportUp без переворота
		float zenith = MathF.Abs( Vector3.Dot( fwd, refUp ) );
		float poleBlend = Math.Clamp( (zenith - 0.78f) / 0.18f, 0f, 1f );
		poleBlend = poleBlend * poleBlend * (3f - 2f * poleBlend);

		Vector3 stableUp = Vector3.Lerp( refUp, transportUp, poleBlend );
		if ( stableUp.LengthSquared < 0.0001f )
			stableUp = transportUp;

		return Rotation.LookAt( fwd, stableUp.Normal );
	}

	private IntroCameraShot FindActiveShot( float time )
	{
		// Идём с конца, чтобы при стыке таймингов (например, 42.5 -> 42.5) побеждал новый шот
		for ( int i = Shots.Count - 1; i >= 0; i-- )
		{
			var shot = Shots[i];
			if ( shot is not null && time >= shot.StartTime && time <= shot.EndTime )
				return shot;
		}

		return null;
	}

	private static Vector3 EvaluatePosition( IntroCameraShot shot, float t )
	{
		Vector3 p0 = shot.StartPoint.WorldPosition;
		if ( !shot.EndPoint.IsValid() )
			return p0;

		Vector3 p2 = shot.EndPoint.WorldPosition;
		if ( !shot.MidPoint.IsValid() )
			return Vector3.Lerp( p0, p2, t );

		Vector3 p1 = shot.MidPoint.WorldPosition;
		float u = 1f - t;
		return (u * u) * p0 + (2f * u * t) * p1 + (t * t) * p2;
	}

	private static float EvaluateEase( float x, CameraEaseType ease )
	{
		x = Math.Clamp( x, 0f, 1f );
		return ease switch
		{
			CameraEaseType.SmoothStep => x * x * (3f - 2f * x),
			CameraEaseType.EaseOutCubic => 1f - MathF.Pow( 1f - x, 3f ),
			CameraEaseType.EaseInOutSine => -(MathF.Cos( MathF.PI * x ) - 1f) * 0.5f,
			CameraEaseType.EaseInCubic => x * x * x,
			CameraEaseType.EaseInOutCubic => x < 0.5f
				? 4f * x * x * x
				: 1f - MathF.Pow( -2f * x + 2f, 3f ) * 0.5f,
			CameraEaseType.EaseOutExpo => x >= 1f ? 1f : 1f - MathF.Pow( 2f, -10f * x ),
			_ => x
		};
	}

	protected override void DrawGizmos()
	{
		if ( !DrawShotGizmos || Shots is null )
			return;

		Gizmo.Transform = WorldTransform.WithPosition( Vector3.Zero ).WithRotation( Rotation.Identity ).WithScale( 1f );

		const int steps = 20;
		for ( int s = 0; s < Shots.Count; s++ )
		{
			var shot = Shots[s];
			if ( shot is null || !shot.StartPoint.IsValid() )
				continue;

			Vector3 prev = EvaluatePosition( shot, 0f );
			Gizmo.Draw.Color = Color.Green;
			Gizmo.Draw.SolidSphere( prev, 6f );

			if ( shot.EndPoint.IsValid() )
			{
				Gizmo.Draw.Color = Color.Cyan;
				for ( int i = 1; i <= steps; i++ )
				{
					Vector3 next = EvaluatePosition( shot, i / (float)steps );
					Gizmo.Draw.Line( prev, next );
					prev = next;
				}

				Gizmo.Draw.Color = Color.Red;
				Gizmo.Draw.SolidSphere( shot.EndPoint.WorldPosition, 6f );
			}

			if ( shot.MidPoint.IsValid() )
			{
				Gizmo.Draw.Color = Color.Yellow.WithAlpha( 0.7f );
				Gizmo.Draw.SolidSphere( shot.MidPoint.WorldPosition, 4.5f );
			}

			if ( shot.LookAtTarget.IsValid() )
			{
				Gizmo.Draw.Color = Color.Orange.WithAlpha( 0.5f );
				Vector3 startLook = shot.LookAtTarget.WorldPosition + shot.StartLookAtOffset;
				Vector3 endLook = shot.LookAtTarget.WorldPosition + shot.EndLookAtOffset;
				Gizmo.Draw.Line( shot.StartPoint.WorldPosition, startLook );
				if ( shot.EndPoint.IsValid() )
					Gizmo.Draw.Line( shot.EndPoint.WorldPosition, endLook );
			}
		}
	}
}