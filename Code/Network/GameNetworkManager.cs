using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Network;

/// <summary>
/// Сетевой каркас игры: поднимает лобби и создаёт игрока для каждого подключения.
///
/// Как пользоваться: один объект на сцену с этим компонентом, в PlayerPrefab указать prefabs/player.prefab.
/// Точки появления: объекты с компонентом SpawnPoint (или список SpawnPoints). Если их нет, игрок
/// появляется на месте менеджера.
///
/// Здесь же будет проверка подключений (вайт-лист, баны, пароль): см. AcceptConnection и ROADMAP, фаза 5.
/// </summary>
[Title( "Game Network Manager" ), Category( "Quasar" ), Icon( "lan" )]
public sealed class GameNetworkManager : Component, Component.INetworkListener
{
	// ================= Лобби =================
	/// <summary>Создать лобби при запуске сцены, если игра ещё не в сети.</summary>
	[Property, Group( "Lobby" )] public bool StartServer { get; set; } = true;
	[Property, Group( "Lobby" )] public string LobbyName { get; set; } = "Project Quasar";
	[Property, Group( "Lobby" ), Range( 1, 64 )] public int MaxPlayers { get; set; } = 32;
	[Property, Group( "Lobby" )] public LobbyPrivacy Privacy { get; set; } = LobbyPrivacy.Public;

	// ================= Игрок =================
	[Property, Group( "Player" )] public PrefabFile PlayerPrefab { get; set; }

	/// <summary>Явный список точек появления. Пусто = все SpawnPoint в сцене.</summary>
	[Property, Group( "Player" )] public List<GameObject> SpawnPoints { get; set; } = new();

	/// <summary>Точка считается занятой, если в этом радиусе стоит другой игрок.</summary>
	[Property, Group( "Player" )] public float SpawnClearRadius { get; set; } = 48f;

	public static GameNetworkManager Current { get; private set; }

	protected override void OnAwake()
	{
		Current = this;
	}

	protected override void OnDestroy()
	{
		if ( Current == this ) Current = null;
	}

	protected override Task OnLoad()
	{
		if ( Scene.IsEditor ) return Task.CompletedTask;

		if ( StartServer && !Networking.IsActive )
		{
			Networking.CreateLobby( new LobbyConfig
			{
				Name = LobbyName,
				MaxPlayers = MaxPlayers,
				Privacy = Privacy
			} );
		}

		return Task.CompletedTask;
	}

	protected override void OnStart()
	{
		// Офлайн-режим (StartServer выкл. и сети нет): OnActive не придёт, создаём игрока сами
		if ( !Networking.IsActive && !StartServer )
			SpawnPlayer( Connection.Local );
	}

	// ---------------------------------------------------------------
	// Подключения
	// ---------------------------------------------------------------

	/// <summary>
	/// Вызывается на хосте, когда кто-то пытается подключиться. false = отказ, reason увидит игрок.
	/// Сюда встанут вайт-лист по SteamId, баны и пароль сервера (фаза 5).
	/// </summary>
	public bool AcceptConnection( Connection channel, ref string reason )
	{
		return true;
	}

	/// <summary>Клиент полностью загрузился: создаём ему игрока (выполняется на хосте).</summary>
	public void OnActive( Connection channel )
	{
		Log.Info( $"[Net] {channel.DisplayName} подключился" );
		SpawnPlayer( channel );
	}

	public void OnDisconnected( Connection channel )
	{
		// Объекты игрока удаляются движком сами (NetworkOrphaned = Destroy в префабе)
		Log.Info( $"[Net] {channel.DisplayName} отключился" );
	}

	// ---------------------------------------------------------------
	// Появление
	// ---------------------------------------------------------------
	public GameObject SpawnPlayer( Connection owner )
	{
		if ( PlayerPrefab is null )
		{
			Log.Warning( "[Net] GameNetworkManager: не задан PlayerPrefab (prefabs/player.prefab)." );
			return null;
		}

		var spawn = PickSpawnTransform();
		string name = owner is null ? "Player" : $"Player - {owner.DisplayName}";

		var player = GameObject.Clone( PlayerPrefab, spawn, null, true, name );

		if ( owner is not null && Networking.IsActive )
			player.NetworkSpawn( owner );

		return player;
	}

	/// <summary>Свободная точка появления (используется при спавне и возрождении).</summary>
	public Transform PickSpawnTransform()
	{
		var points = SpawnPoints.Where( p => p.IsValid() ).Select( p => p.WorldTransform ).ToList();

		if ( points.Count == 0 )
			points = Scene.GetAllComponents<SpawnPoint>().Select( s => s.WorldTransform ).ToList();

		if ( points.Count == 0 )
			return WorldTransform;

		var players = Scene.GetAllComponents<FpsPlayer>().Select( p => p.WorldPosition ).ToList();
		float r2 = SpawnClearRadius * SpawnClearRadius;

		var free = points.Where( t => players.All( p => (p - t.Position).LengthSquared > r2 ) ).ToList();
		var pool = free.Count > 0 ? free : points;

		// Наклон точки появления не переносим на игрока, только поворот по горизонтали
		var chosen = pool[Random.Shared.Next( pool.Count )];
		return new Transform( chosen.Position, Rotation.FromYaw( chosen.Rotation.Yaw() ) );
	}
}
