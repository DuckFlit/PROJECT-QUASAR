using System;
using Sandbox;

/// <summary>Здоровье, выносливость и урон.</summary>
public sealed partial class FpsPlayer
{
	[Sync] public float Health { get; private set; } = 100f;
	[Sync] public float Stamina { get; private set; } = 100f;
	[Sync] public bool IsDead { get; private set; }
	public bool IsExhausted { get; private set; }

	public Action<float> OnDamaged { get; set; }
	public Action OnDied { get; set; }

	TimeSince sinceStaminaSpend = 999f;

	/// <summary>
	/// Нанести урон. Можно вызывать на любой машине: если игроком управляет другой клиент,
	/// запрос уходит владельцу (у него хранится здоровье).
	/// TODO(сеть): для PvP перенести решение об уроне на хост (сейчас владелец доверяет запросу).
	/// </summary>
	public void TakeDamage( float amount )
	{
		if ( amount <= 0f ) return;

		if ( IsProxy )
		{
			RequestDamage( amount );
			return;
		}

		ApplyDamage( amount );
	}

	[Rpc.Owner]
	void RequestDamage( float amount )
	{
		ApplyDamage( amount );
	}

	void ApplyDamage( float amount )
	{
		if ( IsDead || amount <= 0f ) return;

		Health = MathF.Max( 0f, Health - amount );

		float intensity = MathX.Clamp( amount / 35f, 0.3f, 2f );
		float side = Random.Shared.Next( 0, 2 ) == 0 ? -1f : 1f;
		AddCameraPunch( 18f * intensity, side * 3.5f * intensity, -25f * intensity );

		if ( DamageSound is not null )
			Sound.Play( DamageSound, WorldPosition );

		OnDamaged?.Invoke( amount );

		if ( Health <= 0f )
		{
			IsDead = true;
			LockInput = true;
			EndSlide();
			OnDied?.Invoke();
		}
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
