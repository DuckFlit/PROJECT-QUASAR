using System;
using Sandbox;

/// <summary>
/// Задача оружия — одно действие во времени (достать, стрелять, перезаряжать...).
/// Порт системы задач MW Base (sh_tasks.lua): в каждый момент выполняется одна задача;
/// новую можно поставить, только если её приоритет выше текущей (или текущая закончилась).
/// Прерванная задача получает OnInterrupted (например, перезарядка без вставленного магазина).
/// </summary>
public abstract class WeaponTask
{
	public abstract string Name { get; }
	public abstract int Priority { get; }

	/// <summary>Можно ли целиться во время задачи.</summary>
	public virtual bool AllowsAim => false;

	/// <summary>Сколько прошло с начала задачи.</summary>
	public float Elapsed { get; set; }

	public virtual bool CanStart( Weapon w ) => true;
	public virtual void OnStart( Weapon w ) { }

	/// <summary>Каждый кадр. Вернуть true, когда задача закончилась.</summary>
	public abstract bool Tick( Weapon w, float dt );
	public virtual void OnInterrupted( Weapon w ) { }
}

/// <summary>Достать оружие.</summary>
public sealed class DeployTask : WeaponTask
{
	public override string Name => "Deploy";
	public override int Priority => 8;

	public override void OnStart( Weapon w ) => w.OnDeployStart();
	public override bool Tick( Weapon w, float dt ) => Elapsed >= w.Data.DeployTime;
}

/// <summary>Убрать оружие (по окончании оружие становится неактивным).</summary>
public sealed class HolsterTask : WeaponTask
{
	public override string Name => "Holster";
	public override int Priority => 9;

	public override bool Tick( Weapon w, float dt )
	{
		if ( Elapsed < w.Data.HolsterTime ) return false;
		w.OnHolstered();
		return true;
	}
}

/// <summary>Стрельба: одиночный, очередь или автомат. Задача живёт, пока зажат спуск (авто) или не кончилась очередь.</summary>
public sealed class FireTask : WeaponTask
{
	public override string Name => "Fire";
	public override int Priority => 3;
	public override bool AllowsAim => true;

	int burstLeft;
	bool triggerDone;

	public override bool CanStart( Weapon w ) => w.Clip > 0 && w.CanShootNow;

	public override void OnStart( Weapon w )
	{
		burstLeft = w.FireMode == FireModes.Burst ? w.Data.BurstRounds : 1;
		triggerDone = w.Data.TriggerDelay <= 0f;
	}

	public override bool Tick( Weapon w, float dt )
	{
		if ( !triggerDone )
		{
			if ( !w.TriggerHeld ) return true; // отпустили спуск до выстрела
			if ( Elapsed < w.Data.TriggerDelay ) return false;
			triggerDone = true;
		}

		// Несколько выстрелов за кадр при высоком темпе и низком FPS (как в MW Base)
		int guard = 0;
		while ( w.TimeUntilNextShot <= 0f && guard++ < 4 )
		{
			if ( w.Clip <= 0 || !w.CanShootNow ) return true;

			w.ShootOnce( w.FireMode == FireModes.Burst ? w.Data.BurstInterval : w.Data.FireInterval );

			if ( w.FireMode == FireModes.Burst )
			{
				if ( --burstLeft <= 0 ) return true;
			}
			else if ( w.FireMode == FireModes.Semi )
			{
				return true;
			}
			else if ( !w.TriggerHeld )
			{
				return true;
			}
		}

		if ( w.FireMode == FireModes.Auto && !w.TriggerHeld ) return true;
		return false;
	}
}

/// <summary>Передёргивание затвора после выстрела (болтовка, помпа).</summary>
public sealed class RechamberTask : WeaponTask
{
	public override string Name => "Rechamber";
	public override int Priority => 4;

	public override bool Tick( Weapon w, float dt ) => Elapsed >= w.Data.RechamberTime;
}

/// <summary>
/// Перезарядка: тактическая (патрон в патроннике остаётся) и пустая.
/// Магазин считается вставленным после ReloadCommitFraction времени: отмена после этого патроны не теряет.
/// </summary>
public sealed class ReloadTask : WeaponTask
{
	public override string Name => "Reload";
	public override int Priority => 5;

	bool empty;
	bool committed;
	public float Duration { get; private set; }

	public override bool CanStart( Weapon w ) => w.Reserve > 0 && w.Clip < w.Data.MaxLoaded;

	public override void OnStart( Weapon w )
	{
		empty = w.Clip <= 0;
		committed = false;
		Duration = empty ? w.Data.ReloadEmptyTime : w.Data.ReloadTime;
		w.OnReloadStart( empty, Duration );
	}

	public override bool Tick( Weapon w, float dt )
	{
		if ( !committed && Elapsed >= Duration * w.Data.ReloadCommitFraction )
		{
			committed = true;
			w.CommitReload( empty );
		}

		if ( Elapsed < Duration ) return false;
		w.OnReloadFinish();
		return true;
	}

	public override void OnInterrupted( Weapon w )
	{
		if ( !committed ) w.OnReloadCancel();
	}
}

/// <summary>Переключение режима огня.</summary>
public sealed class FireModeTask : WeaponTask
{
	public override string Name => "FireMode";
	public override int Priority => 4;
	public override bool AllowsAim => true;

	public override void OnStart( Weapon w ) => w.CycleFireMode();
	public override bool Tick( Weapon w, float dt ) => Elapsed >= w.Data.FireModeSwitchTime;
}
