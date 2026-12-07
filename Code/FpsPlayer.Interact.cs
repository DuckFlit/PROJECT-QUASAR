using System;
using System.Collections.Generic;
using Sandbox;

/// <summary>
/// Сетевые взаимодействия и уведомления игрока.
///
/// Взаимодействие: клиент → [Rpc.Host] HostInteract → хост проверяет (свой ли это игрок, жив ли,
/// дистанция, доступ, пауза) → Interactable.HostExecute (состояние мира, только хост) →
/// [Rpc.Broadcast] → у всех Interactable.ApplyEffects (звук, пауза, OnInteracted).
/// Отказ возвращается владельцу уведомлением.
///
/// RPC идут через объект игрока: он сетевой всегда, а двери, кнопки и ящики в сцене не обязаны быть
/// сетевыми объектами, чтобы на них можно было нажать.
/// </summary>
public sealed partial class FpsPlayer
{
	// =====================================================================
	//  Уведомления (только у своего игрока)
	// =====================================================================
	public enum NoticeKind
	{
		Info = 0,
		Good = 1,
		Bad = 2
	}

	public struct Notice
	{
		public string Tag;
		public string Text;
		public NoticeKind Kind;
		public float Duration;
		public TimeSince Age;
	}

	const int MaxNotices = 4;
	readonly List<Notice> notices = new();

	public IReadOnlyList<Notice> Notices => notices;

	/// <summary>Меняется при каждом добавлении или удалении уведомления (для перерисовки UI).</summary>
	public int NoticeVersion { get; private set; }

	/// <summary>Показать уведомление своему игроку. У чужих игроков ничего не делает.</summary>
	public void Notify( string tag, string text, NoticeKind kind = NoticeKind.Info, float duration = 4f )
	{
		if ( IsProxy || string.IsNullOrWhiteSpace( text ) ) return;

		// Одинаковое уведомление подряд не дублируем, а обновляем
		if ( notices.Count > 0 && notices[^1].Text == text )
			notices.RemoveAt( notices.Count - 1 );

		notices.Add( new Notice { Tag = tag ?? "", Text = text, Kind = kind, Duration = MathF.Max( 0.5f, duration ), Age = 0 } );
		while ( notices.Count > MaxNotices )
			notices.RemoveAt( 0 );

		NoticeVersion++;
	}

	/// <summary>Уведомление этому игроку от хоста (результат действия, отказ, событие).</summary>
	[Rpc.Owner]
	public void SendNotice( string tag, string text, int kind, float duration )
	{
		if ( !FromHost ) return;
		Notify( tag, text, (NoticeKind)kind, duration );
	}

	void UpdateNotices()
	{
		if ( notices.RemoveAll( n => n.Age > n.Duration ) > 0 )
			NoticeVersion++;
	}

	/// <summary>Вызов пришёл от хоста (или локальный). Для RPC, которые клиенты не должны вызывать сами.</summary>
	static bool FromHost => !Rpc.Calling || Rpc.Caller is null || Rpc.Caller.IsHost;

	// =====================================================================
	//  Взаимодействия
	// =====================================================================
	TimeSince sinceInteractRequest = 999f;

	/// <summary>
	/// Нажать на Interactable. LocalOnly-действия и офлайн выполняются сразу, остальное через хост.
	/// Возвращает false, если действие недоступно уже на клиенте.
	/// </summary>
	public bool RequestInteract( Interactable target, InteractAction action )
	{
		if ( IsProxy || target is null || action is null ) return false;

		if ( IsRestrained && !action.LocalOnly )
		{
			Notify( "ОТКАЗ", "РУКИ СВЯЗАНЫ", NoticeKind.Bad, 2f );
			return false;
		}

		if ( target.GetState( GameObject, action, out var reason ) != ActionState.Available )
		{
			if ( !string.IsNullOrEmpty( reason ) )
				Notify( "ОТКАЗ", reason, NoticeKind.Bad, 2f );
			return false;
		}

		if ( action.LocalOnly || !Networking.IsActive )
			return target.TryInteract( GameObject, action );

		int actionIndex = target.IndexOf( action );
		if ( actionIndex < 0 ) return false;

		// Защита от повторной отправки, пока ответ хоста ещё в пути
		if ( sinceInteractRequest < 0.2f ) return false;
		sinceInteractRequest = 0;

		HostInteract( target.GameObject.Id, target.LocalIndex, actionIndex );
		return true;
	}

	[Rpc.Host]
	void HostInteract( Guid objectId, int componentIndex, int actionIndex )
	{
		// Просить можно только за своего игрока
		if ( Rpc.Calling && Rpc.Caller is not null && GameObject.Network.Active && Rpc.Caller.Id != GameObject.Network.OwnerId )
		{
			Log.Warning( $"[Interact] {Rpc.Caller.DisplayName} пытался действовать за чужого игрока {GameObject.Name}" );
			return;
		}

		var target = Interactable.Resolve( Scene, objectId, componentIndex );
		var action = target?.GetAction( actionIndex );
		if ( target is null || action is null || action.LocalOnly )
		{
			Log.Info( $"[Interact] {GameObject.Name}: цель не найдена ({objectId} #{componentIndex}, действие {actionIndex})" );
			return;
		}

		if ( IsRestrained )
		{
			DenyInteract( "РУКИ СВЯЗАНЫ" );
			return;
		}

		if ( IsDead )
		{
			DenyInteract( "НЕДОСТУПНО" );
			return;
		}

		if ( !target.HostValidate( GameObject, EyePosition, action, out var reason ) )
		{
			Log.Info( $"[Interact] отказ {GameObject.Name} → {target.GameObject.Name} {action.ActionId}: {reason} (дист {EyePosition.Distance( target.TargetPosition ):F0})" );
			DenyInteract( reason );
			return;
		}

		target.HostExecute( GameObject, action );
		BroadcastInteractEffects( objectId, componentIndex, actionIndex );
	}

	[Rpc.Broadcast]
	void BroadcastInteractEffects( Guid objectId, int componentIndex, int actionIndex )
	{
		if ( !FromHost ) return;

		var target = Interactable.Resolve( Scene, objectId, componentIndex );
		var action = target?.GetAction( actionIndex );
		if ( action is null ) return;

		target.ApplyEffects( GameObject, action );
	}

	void DenyInteract( string reason )
	{
		SendNotice( "ОТКАЗ", string.IsNullOrEmpty( reason ) ? "НЕДОСТУПНО" : reason, (int)NoticeKind.Bad, 2f );
	}
}
