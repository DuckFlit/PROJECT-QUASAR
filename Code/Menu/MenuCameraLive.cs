using Sandbox;
using System;

public sealed class MenuCameraLive : Component
{
	[Group( "Параллакс от мышки" ), Property] public float MouseYaw { get; set; } = 2.5f;
	[Group( "Параллакс от мышки" ), Property] public float MousePitch { get; set; } = 1.6f;
	[Group( "Параллакс от мышки" ), Property] public float MouseShift { get; set; } = 4.0f;
	[Group( "Параллакс от мышки" ), Property] public float Smoothness { get; set; } = 4.5f;

	[Group( "Дыхание камеры" ), Property] public float BreathSpeed { get; set; } = 0.65f;
	[Group( "Дыхание камеры" ), Property] public float BreathPosAmount { get; set; } = 1.2f;
	[Group( "Дыхание камеры" ), Property] public float BreathRollAmount { get; set; } = 0.35f;

	[Group( "Фокус при наведении" ), Property] public bool AutoRaycastFocus { get; set; } = true;
	[Group( "Фокус при наведении" ), Property] public float MaxRayDistance { get; set; } = 1000f;
	[Group( "Фокус при наведении" ), Property] public float FocusFovDelta { get; set; } = 4.5f;
	[Group( "Фокус при наведении" ), Property, Range( 0f, 1f )] public float FocusLookWeight { get; set; } = 0.18f;
	[Group( "Фокус при наведении" ), Property] public Vector3 FocusOffset { get; set; } = Vector3.Zero;
	[Group( "Фокус при наведении" ), Property] public float FocusLookSmoothness { get; set; } = 4.0f;
	[Group( "Фокус при наведении" ), Property] public float FocusFovSmoothness { get; set; } = 4.5f;
	[Group( "Фокус при наведении" ), Property, Range( 80f, 450f )] public float ScreenStickRadius { get; set; } = 210f;
	[Group( "Фокус при наведении" ), Property, Range( 0f, 0.5f )] public float HoverGraceTime { get; set; } = 0.15f;

	private CameraComponent _camera;
	private Vector3 _basePos;
	private Rotation _baseRot;
	private float _baseFov = 70f;

	private GameObject _manualTarget;
	private GameObject _activeTarget;
	private float _graceTimer;
	private float _currentFocusWeight;

	protected override void OnStart()
	{
		_basePos = LocalPosition;
		_baseRot = LocalRotation;

		_camera = Components.Get<CameraComponent>();
		if ( _camera.IsValid() )
		{
			_baseFov = _camera.FieldOfView;
		}
	}

	/// <summary>
	/// Можно вызывать вручную из скриптов кнопок или UI при наведении (передай null, чтобы сбросить).
	/// </summary>
	public void SetFocusTarget( GameObject target )
	{
		_manualTarget = target;
	}

	protected override void OnUpdate()
	{
		float t = Time.Now;
		float dt = Math.Min( Time.Delta, 0.05f );

		Vector2 screen = Screen.Size;
		Vector2 mousePos = Mouse.Position;
		bool hasScreen = screen.x > 1f && screen.y > 1f;

		// 1. Поиск цели + удержание по экранной позиции при движении камеры
		GameObject candidate = _manualTarget;

		if ( !candidate.IsValid() && AutoRaycastFocus && _camera.IsValid() )
		{
			var ray = _camera.ScreenPixelToRay( mousePos );
			var tr = Scene.Trace.Ray( ray, MaxRayDistance ).Run();

			if ( tr.Hit && tr.GameObject.IsValid() )
			{
				var interactable = tr.GameObject.Components.Get<MenuInteractable>( FindMode.EverythingInSelfAndAncestors );
				if ( interactable.IsValid() )
				{
					candidate = interactable.GameObject;
				}
			}
		}

		// Если луч соскользнул из-за движения камеры, но курсор всё ещё рядом с активной целью — держим её
		if ( !candidate.IsValid() && !_manualTarget.IsValid() && _activeTarget.IsValid() && _camera.IsValid() && hasScreen )
		{
			Vector3 worldFocus = _activeTarget.WorldPosition + _activeTarget.WorldRotation * FocusOffset;
			Vector2 projected = _camera.PointToScreenPixels( worldFocus );
			if ( projected.Distance( mousePos ) <= ScreenStickRadius )
			{
				candidate = _activeTarget;
			}
		}

		if ( candidate.IsValid() )
		{
			_activeTarget = candidate;
			_graceTimer = HoverGraceTime;
		}
		else if ( _graceTimer > 0f )
		{
			_graceTimer -= dt;
			if ( _graceTimer <= 0f )
			{
				_activeTarget = null;
			}
		}
		else
		{
			_activeTarget = null;
		}

		// 2. Параллакс от мышки
		float mx = 0f;
		float my = 0f;

		if ( hasScreen )
		{
			mx = Math.Clamp( (mousePos.x / screen.x) * 2f - 1f, -1f, 1f );
			my = Math.Clamp( (mousePos.y / screen.y) * 2f - 1f, -1f, 1f );
		}

		// 3. Дыхание камеры
		float breathY = MathF.Sin( t * BreathSpeed ) * BreathPosAmount;
		float breathZ = MathF.Cos( t * BreathSpeed * 0.73f ) * (BreathPosAmount * 0.6f);
		float breathRoll = MathF.Sin( t * BreathSpeed * 0.52f ) * BreathRollAmount;

		Angles offsetAngles = new Angles(
			my * MousePitch,
			-mx * MouseYaw,
			breathRoll
		);

		Rotation targetRot = _baseRot * Rotation.From( offsetAngles );

		// 4. Плавный фокус и зум
		bool hasFocus = _activeTarget.IsValid();
		float desiredWeight = hasFocus ? FocusLookWeight : 0f;
		float weightRate = hasFocus ? FocusLookSmoothness : FocusLookSmoothness * 0.75f;
		_currentFocusWeight = _currentFocusWeight.LerpTo( desiredWeight, Math.Clamp( dt * weightRate, 0f, 1f ) );

		float targetFov = _baseFov;

		if ( hasFocus )
		{
			Vector3 focusPoint = _activeTarget.WorldPosition + _activeTarget.WorldRotation * FocusOffset;
			Vector3 toTarget = focusPoint - WorldPosition;
			if ( toTarget.LengthSquared > 1f )
			{
				Rotation lookWorld = Rotation.LookAt( toTarget.Normal, Vector3.Up );
				Rotation lookLocal = GameObject.Parent.IsValid()
					? GameObject.Parent.WorldRotation.Inverse * lookWorld
					: lookWorld;

				targetRot = Rotation.Slerp( targetRot, lookLocal, _currentFocusWeight );
			}

			targetFov = _baseFov - FocusFovDelta;
		}

		Vector3 localOffset =
			_baseRot.Right * (mx * MouseShift + breathY * 0.4f) +
			_baseRot.Up * (-my * (MouseShift * 0.6f) + breathZ);

		Vector3 targetPos = _basePos + localOffset;

		float moveLerp = Math.Clamp( dt * Smoothness, 0f, 1f );
		float fovLerp = Math.Clamp( dt * FocusFovSmoothness, 0f, 1f );

		LocalPosition = LocalPosition.LerpTo( targetPos, moveLerp );
		LocalRotation = Rotation.Slerp( LocalRotation, targetRot, moveLerp );

		if ( _camera.IsValid() )
		{
			_camera.FieldOfView = _camera.FieldOfView.LerpTo( targetFov, fovLerp );
		}
	}
}