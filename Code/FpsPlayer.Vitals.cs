using System;
using Sandbox;

/// <summary>Здоровье, выносливость и урон. Смерть и возрождение: FpsPlayer.Death.cs.</summary>
public sealed partial class FpsPlayer
{
	[Sync] public float Health { get; private set; } = 100f;
	[Sync] public float Stamina { get; private set; } = 100f;
	public bool IsExhausted { get; private set; }

	public Action<float> OnDamaged { get; set; }
	public Action OnDied { get; set; }

	TimeSince sinceStaminaSpend = 999f;

	/// <summary>Урон без направления (падение, яд, кровотечение).</summary>
	public void TakeDamage( float amount ) => TakeDamage( amount, Vector3.Zero );

	/// <summary>
	/// Урон с направлением: sourcePosition = откуда прилетело (стрелок, взрыв). Vector3.Zero = неизвестно.
	/// Можно вызывать на любой машине: если игроком управляет другой клиент, запрос уходит владельцу.
	/// TODO(сеть): для PvP перенести решение об уроне на хост (сейчас владелец доверяет запросу).
	/// </summary>
	public void TakeDamage( float amount, Vector3 sourcePosition )
	{
		if ( amount <= 0f ) return;

		if ( IsProxy )
		{
			RequestDamage( amount, sourcePosition );
			return;
		}

		ApplyDamage( amount, sourcePosition );
	}

	[Rpc.Owner]
	void RequestDamage( float amount, Vector3 sourcePosition )
	{
		ApplyDamage( amount, sourcePosition );
	}

	void ApplyDamage( float amount, Vector3 sourcePosition )
	{
		if ( IsDead || amount <= 0f ) return;

		Health = MathF.Max( 0f, Health - amount );
		sinceDamage = 0;

		float intensity = MathX.Clamp( amount / 35f, 0.3f, 2f );
		DamageFlash = MathF.Min( 1f, DamageFlash + 0.35f + intensity * 0.3f );

		// Вздрагивание: голова уходит ОТ попадания (MW). Без направления: случайный бок.
		float side, front;
		if ( sourcePosition != Vector3.Zero )
		{
			var to = (sourcePosition - WorldPosition).WithZ( 0 );
			var yawRot = Rotation.FromYaw( EyeAngles.yaw );
			side = to.Length > 1f ? Vector3.Dot( to.Normal, yawRot.Right ) : 0f;
			front = to.Length > 1f ? Vector3.Dot( to.Normal, yawRot.Forward ) : 1f;

			float yaw = MathF.Atan2( side, front ) * (180f / MathF.PI);
			hitIndicators.Add( new HitIndicator { WorldYaw = yaw, Strength = MathX.Clamp( intensity, 0.3f, 1f ), Age = 0 } );
		}
		else
		{
			side = Random.Shared.Next( 0, 2 ) == 0 ? -1f : 1f;
			front = 1f;
		}

		float m = CameraMotion;
		pitchVelocity -= 14f * intensity * front * m;   // спереди: голову откидывает назад-вверх
		roll -= side * 4.5f * intensity * m;             // справа: крен влево
		lagYaw += side * 3f * intensity * m;             // голова отворачивается
		landVelocity -= 20f * intensity;
		AddShake( 0.25f + 0.25f * intensity );

		if ( DamageSound is not null )
			Sound.Play( DamageSound, WorldPosition );

		OnDamaged?.Invoke( amount );

		if ( Health <= 0f )
			Die();
	}

	public void Heal( float amount )
	{
		if ( IsProxy || IsDead || amount <= 0f ) return;
		Health = MathF.Min( MaxHealth, Health + amount );
	}

	void SpendStamina( float amount )
	{
		if ( amount <= 0f ) return;

		Stamina = MathF.Max( 0f, Stamina - amount );
		sinceStaminaSpend = 0;

		if ( Stamina <= 0.01f )
		{
			Stamina = 0f;
			IsExhausted = true;
			fastRunLatched = false;
		}
	}

	void UpdateStamina( float dt )
	{
		if ( isFastRunning )
		{
			SpendStamina( FastRunStaminaDrain * dt );
		}
		else if ( isRunning )
		{
			SpendStamina( RunStaminaDrain * dt );
		}
		else if ( sinceStaminaSpend >= StaminaRegenDelay && climb == ClimbState.None && !isSliding && !isDiving )
		{
			bool moving = cc.Velocity.WithZ( 0 ).Length > 20f;
			float regen = moving ? StaminaRegenWalk : StaminaRegenIdle;

			// В приседе и лёжа отдыхается быстрее
			if ( Stance == PlayerStance.Crouch ) regen *= 1.15f;
			else if ( Stance == PlayerStance.Prone ) regen *= 1.3f;

			Stamina = MathF.Min( MaxStamina, Stamina + regen * dt );

			if ( IsExhausted && Stamina >= ExhaustionThreshold )
				IsExhausted = false;
		}
	}
}
