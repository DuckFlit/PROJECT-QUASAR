using Sandbox;
using System;
using System.Collections.Generic;

public enum CameraEaseType
{
	Linear,
	SmoothStep,
	EaseOutCubic,
	EaseInOutSine
}

public class IntroCameraShot
{
	[Property] public string Name { get; set; } = "Shot";
	[Property] public float StartTime { get; set; } = 28.0f;
	[Property] public float EndTime { get; set; } = 36.0f;

	[Group( "Траектория" ), Property] public GameObject StartPoint { get; set; }
	[Group( "Траектория" ), Property] public GameObject EndPoint { get; set; }
	[Group( "Траектория" ), Property] public GameObject LookAtTarget { get; set; } // Если задан — камера держит объект в кадре
	[Group( "Траектория" ), Property] public CameraEaseType Ease { get; set; } = CameraEaseType.EaseInOutSine;

	[Group( "Оптика" ), Property, Range( 15f, 110f )] public float StartFov { get; set; } = 50f;
	[Group( "Оптика" ), Property, Range( 15f, 110f )] public float EndFov { get; set; } = 44f;
	[Group( "Оптика" ), Property, Range( -25f, 25f )] public float StartRoll { get; set; } = 0f;
	[Group( "Оптика" ), Property, Range( -25f, 25f )] public float EndRoll { get; set; } = 0f;

	[Group( "Живая камера" ), Property, Range( 0f, 3f )] public float HandheldIntensity { get; set; } = 0.25f;
	[Group( "Живая камера" ), Property, Range( 0.1f, 5f )] public float HandheldSpeed { get; set; } = 0.85f;
}

public sealed class IntroCameraDirector : Component
{
	[Property] public IntroSequenceController IntroController { get; set; }
	[Property] public CameraComponent TargetCamera { get; set; }
	[Property] public List<IntroCameraShot> Shots { get; set; } = new();

	private float _fallbackTime;

	protected override void OnUpdate()
	{
		var cam = TargetCamera ?? Components.Get<CameraComponent>();
		if ( cam is null || !cam.IsValid() || Shots is null || Shots.Count == 0 )
			return;

		float time;
		if ( IntroController.IsValid() )
		{
			time = IntroController.CurrentTime;
		}
		else
		{
			_fallbackTime += Time.Delta;
			time = _fallbackTime;
		}

		IntroCameraShot activeShot = FindActiveShot( time );
		if ( activeShot is null || !activeShot.StartPoint.IsValid() )
			return;

		float duration = MathF.Max( 0.01f, activeShot.EndTime - activeShot.StartTime );
		float rawT = Math.Clamp( (time - activeShot.StartTime) / duration, 0f, 1f );
		float t = EvaluateEase( rawT, activeShot.Ease );

		// Позиция: если EndPoint не указан, камера стоит на StartPoint (статичный план с зумом/тряской)
		Vector3 pos = activeShot.EndPoint.IsValid()
			? Vector3.Lerp( activeShot.StartPoint.WorldPosition, activeShot.EndPoint.WorldPosition, t )
			: activeShot.StartPoint.WorldPosition;

		// Поворот: либо следим за LookAtTarget, либо плавно крутимся между StartPoint и EndPoint
		Rotation rot;
		if ( activeShot.LookAtTarget.IsValid() )
		{
			Vector3 dir = (activeShot.LookAtTarget.WorldPosition - pos).Normal;
			rot = dir.LengthSquared > 0.0001f
				? Rotation.LookAt( dir, Vector3.Up )
				: activeShot.StartPoint.WorldRotation;
		}
		else if ( activeShot.EndPoint.IsValid() )
		{
			rot = Rotation.Slerp( activeShot.StartPoint.WorldRotation, activeShot.EndPoint.WorldRotation, t );
		}
		else
		{
			rot = activeShot.StartPoint.WorldRotation;
		}

		// Лёгкий крен (Dutch angle / наклон на пролёте)
		float roll = MathX.Lerp( activeShot.StartRoll, activeShot.EndRoll, t );

		// Плавное "дыхание" ручной камеры без резкой дёрганности
		float shakePitch = 0f;
		float shakeYaw = 0f;
		float shakeRoll = 0f;

		if ( activeShot.HandheldIntensity > 0.001f )
		{
			float s = time * activeShot.HandheldSpeed;
			float amp = activeShot.HandheldIntensity;

			shakePitch = (MathF.Sin( s * 1.3f ) * 0.6f + MathF.Sin( s * 2.7f ) * 0.4f) * amp;
			shakeYaw = (MathF.Cos( s * 1.1f ) * 0.6f + MathF.Sin( s * 2.1f ) * 0.4f) * amp;
			shakeRoll = MathF.Sin( s * 0.85f ) * amp * 0.5f;
		}

		var angles = rot.Angles();
		angles.pitch += shakePitch;
		angles.yaw += shakeYaw;
		angles.roll += roll + shakeRoll;

		cam.WorldPosition = pos;
		cam.WorldRotation = angles.ToRotation();
		cam.FieldOfView = MathX.Lerp( activeShot.StartFov, activeShot.EndFov, t );
	}

	private IntroCameraShot FindActiveShot( float time )
	{
		for ( int i = 0; i < Shots.Count; i++ )
		{
			var shot = Shots[i];
			if ( shot is not null && time >= shot.StartTime && time <= shot.EndTime )
				return shot;
		}

		return null;
	}

	private static float EvaluateEase( float x, CameraEaseType ease )
	{
		x = Math.Clamp( x, 0f, 1f );
		return ease switch
		{
			CameraEaseType.SmoothStep => x * x * (3f - 2f * x),
			CameraEaseType.EaseOutCubic => 1f - MathF.Pow( 1f - x, 3f ),
			CameraEaseType.EaseInOutSine => -(MathF.Cos( MathF.PI * x ) - 1f) * 0.5f,
			_ => x
		};
	}
}
