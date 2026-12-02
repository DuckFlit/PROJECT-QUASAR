using System;
using System.Collections.Generic;
using Sandbox;

public enum InteractionType
{
	Use,      // Обычное действие (кнопка, рубильник, диалог)
	Door,     // Дверь / люк
	Loot,     // Обыск / подбор
	Inspect,  // Осмотр / чтение записки
	Carry,    // Встроенное физическое таскание (нужен Rigidbody на объекте)
	Custom    // Своё действие
}

/// <summary>Что делать с действием, если требование (тег игрока) не выполнено.</summary>
public enum RequirementMode
{
	/// <summary>Действие вообще не показывается.</summary>
	Hide,

	/// <summary>Действие показывается заблокированным, с причиной.</summary>
	ShowLocked
}

/// <summary>Состояние действия для конкретного игрока.</summary>
public enum ActionState
{
	Available,
	Locked,
	Hidden
}

public sealed class InteractAction
{
	[Property] public InteractionType Type { get; set; } = InteractionType.Use;
	[Property] public string Title { get; set; } = "ВЗАИМОДЕЙСТВОВАТЬ";
	[Property] public string Subtitle { get; set; } = "";
	[Property] public string ActionId { get; set; } = "";

	/// <summary>Название иконки Material Icons (например "meeting_room"). Пусто = по типу действия.</summary>
	[Property] public string Icon { get; set; } = "";

	/// <summary>Выключенное действие не показывается и не срабатывает (можно включать из кода).</summary>
	[Property] public bool Enabled { get; set; } = true;

	[Property] public bool HoldToInteract { get; set; } = false;
	[Property, Range( 0.1f, 5f )] public float HoldDuration { get; set; } = 0.6f;

	[Property] public bool IsLocked { get; set; } = false;
	[Property] public string LockedSubtitle { get; set; } = "ЗАБЛОКИРОВАНО";

	/// <summary>Пауза между срабатываниями, сек. 0 = без паузы.</summary>
	[Property, Range( 0f, 60f )] public float Cooldown { get; set; } = 0f;

	/// <summary>Одноразовое действие: после срабатывания пропадает (пока не сбросить Consumed).</summary>
	[Property] public bool OneShot { get; set; } = false;

	/// <summary>
	/// Требуемый тег на GameObject игрока (например "police", "medic", "key_red").
	/// Так владелец сервера настраивает доступ прямо в инспекторе, без кода.
	/// </summary>
	[Property] public string RequiredTag { get; set; } = "";

	[Property] public RequirementMode WhenRequirementFails { get; set; } = RequirementMode.ShowLocked;
	[Property] public string RequirementSubtitle { get; set; } = "НЕТ ДОСТУПА";

	[Property] public SoundEvent Sound { get; set; }

	/// <summary>Действие уже использовано (для OneShot). Не сериализуется.</summary>
	public bool Consumed { get; set; }

	private TimeSince _sinceUse = 999f;

	/// <summary>Сколько секунд осталось до конца паузы.</summary>
	public float CooldownRemaining => Cooldown > 0f ? MathF.Max( 0f, Cooldown - _sinceUse ) : 0f;

	public void MarkUsed()
	{
		_sinceUse = 0;
		if ( OneShot ) Consumed = true;
	}

	public string GetTag() => Type switch
	{
		InteractionType.Door => "DOOR",
		InteractionType.Loot => "LOOT",
		InteractionType.Inspect => "INFO",
		InteractionType.Carry => "GRAB",
		InteractionType.Use => "ACT",
		_ => "SYS"
	};

	public string GetIcon()
	{
		if ( !string.IsNullOrWhiteSpace( Icon ) )
			return Icon;

		return Type switch
		{
			InteractionType.Door => "meeting_room",
			InteractionType.Loot => "work",
			InteractionType.Inspect => "visibility",
			InteractionType.Carry => "pan_tool",
			InteractionType.Use => "touch_app",
			_ => "flash_on"
		};
	}
}

public sealed class Interactable : Component
{
	/// <summary>Название самого объекта в шапке карточки (например: "ЯЩИК БК", "ДВЕРЬ КПП").</summary>
	[Property, Group( "UI" )] public string ObjectName { get; set; } = "ОБЪЕКТ";

	/// <summary>
	/// Принудительная подпись клавиши. Пусто (рекомендуется) = берётся реальная клавиша из настроек ввода,
	/// поэтому ребинды и геймпад показываются правильно.
	/// </summary>
	[Property, Group( "UI" )] public string KeyLabelOverride { get; set; } = "";

	/// <summary>Список действий на объекте. Переключаются колёсиком мыши.</summary>
	[Property, Group( "Actions" )]
	public List<InteractAction> Actions { get; set; } = new()
	{
		new InteractAction { Type = InteractionType.Use, Title = "ВЗАИМОДЕЙСТВОВАТЬ" }
	};

	[Property, Group( "Settings" )] public float MaxDistance { get; set; } = 100f;
	[Property, Group( "Settings" )] public Vector3 TargetOffset { get; set; } = new Vector3( 0f, 0f, 15f );
	[Property, Group( "Settings" )] public bool RequireLineOfSight { get; set; } = true;

	/// <summary>Выбор при нескольких подходящих целях: больший приоритет выигрывает.</summary>
	[Property, Group( "Settings" )] public int Priority { get; set; } = 0;

	/// <summary>
	/// Если нет коллайдера под прицелом, объект всё равно можно выбрать по "конусу" вокруг центра.
	/// Для больших объектов (двери, шкафы) лучше выключить: они выбираются точным лучом.
	/// </summary>
	[Property, Group( "Settings" )] public bool AllowConeAssist { get; set; } = true;

	// ================= Подсветка контуром =================
	[Property, Group( "Highlight" )] public bool UseHighlight { get; set; } = true;
	[Property, Group( "Highlight" )] public Color HighlightColor { get; set; } = new Color( 0.78f, 0.86f, 0.70f, 1f );
	[Property, Group( "Highlight" ), Range( 0.05f, 1f )] public float HighlightWidth { get; set; } = 0.2f;

	// ================= Настройки таскания (если есть действие типа Carry) =================
	[Property, Group( "Carry" )] public float CarryDistance { get; set; } = 62f;
	[Property, Group( "Carry" )] public float CarryStrength { get; set; } = 16f;
	[Property, Group( "Carry" )] public float ThrowForce { get; set; } = 360f;
	[Property, Group( "Carry" )] public float MaxCarryBreakDistance { get; set; } = 120f;

	/// <summary>Событие срабатывания: передаёт игрока и конкретное выбранное действие.</summary>
	[Property, Group( "Events" )] public Action<GameObject, InteractAction> OnInteracted { get; set; }

	/// <summary>То же событие для подписки из кода: obj.Interacted += ...</summary>
	public event Action<GameObject, InteractAction> Interacted;

	/// <summary>
	/// Дополнительная проверка из кода (роли, инвентарь, серверные правила).
	/// Если вернёт false, действие скрывается. Для настройки без кода используй RequiredTag.
	/// </summary>
	public Func<GameObject, InteractAction, bool> CanInteractCondition { get; set; }

	public Vector3 TargetPosition => WorldPosition + TargetOffset;

	private HighlightOutline _outline;

	/// <summary>Состояние действия для игрока: доступно, заблокировано (с причиной) или скрыто.</summary>
	public ActionState GetState( GameObject interactor, InteractAction action, out string reason )
	{
		reason = null;

		if ( action is null || !action.Enabled || action.Consumed )
			return ActionState.Hidden;

		if ( CanInteractCondition is not null && !CanInteractCondition( interactor, action ) )
			return ActionState.Hidden;

		if ( !string.IsNullOrWhiteSpace( action.RequiredTag ) )
		{
			bool hasTag = interactor is not null && interactor.Tags.Has( action.RequiredTag );
			if ( !hasTag )
			{
				if ( action.WhenRequirementFails == RequirementMode.Hide )
					return ActionState.Hidden;

				reason = string.IsNullOrWhiteSpace( action.RequirementSubtitle ) ? "НЕТ ДОСТУПА" : action.RequirementSubtitle;
				return ActionState.Locked;
			}
		}

		if ( action.IsLocked )
		{
			reason = action.LockedSubtitle;
			return ActionState.Locked;
		}

		float cd = action.CooldownRemaining;
		if ( cd > 0f )
		{
			reason = "ПАУЗА " + MathF.Ceiling( cd ).ToString( "F0" ) + " С";
			return ActionState.Locked;
		}

		return ActionState.Available;
	}

	/// <summary>
	/// Единая точка входа для взаимодействия. Проверяет доступность, паузу, играет звук и вызывает события.
	/// Для мультиплеера оборачивай именно этот метод (клиент просит, хост выполняет).
	/// </summary>
	public bool TryInteract( GameObject interactor, InteractAction action )
	{
		if ( GetState( interactor, action, out _ ) != ActionState.Available )
			return false;

		if ( action.Sound is not null )
			Sound.Play( action.Sound, TargetPosition );

		action.MarkUsed();

		OnInteracted?.Invoke( interactor, action );
		Interacted?.Invoke( interactor, action );
		return true;
	}

	/// <summary>Старое имя метода, оставлено для совместимости.</summary>
	public void Trigger( GameObject interactor, InteractAction action )
	{
		TryInteract( interactor, action );
	}

	/// <summary>Включает или выключает контурную подсветку объекта (нужен компонент Highlight на камере).</summary>
	public void SetHighlighted( bool on )
	{
		if ( !UseHighlight ) on = false;

		if ( on )
		{
			if ( !_outline.IsValid() )
				_outline = GameObject.Components.GetOrCreate<HighlightOutline>();

			_outline.Color = HighlightColor;
			_outline.ObscuredColor = HighlightColor.WithAlpha( 0.12f );
			_outline.Width = HighlightWidth;
			_outline.Enabled = true;
		}
		else if ( _outline.IsValid() )
		{
			_outline.Enabled = false;
		}
	}

	protected override void OnDisabled()
	{
		SetHighlighted( false );
	}

	protected override void OnStart()
	{
		// Переносимые предметы: любой игрок должен уметь забрать владение (иначе другие не видят, как предмет несут).
		// Менять режим может только владелец (обычно хост), поэтому делаем это у него.
		bool carryable = Actions.Exists( a => a is not null && a.Type == InteractionType.Carry );
		if ( carryable && Network.Active && !IsProxy )
			GameObject.Network.SetOwnerTransfer( OwnerTransfer.Takeover );
	}
}