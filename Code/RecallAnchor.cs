using System.Linq;
using Sandbox;

namespace LiminalTeleport;

public sealed class RecallAnchor : Component
{
	[Sync( SyncFlags.FromHost )] internal GameObject PlayerObject { get; set; }
	[Sync( SyncFlags.FromHost )] internal Vector3 Point { get; private set; }
	[Sync( SyncFlags.FromHost )] internal Vector3 Normal { get; private set; }
	[Sync( SyncFlags.FromHost )] internal float Lifetime { get; private set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil Ends { get; set; }

	internal float Remaining => Ends.Relative;

	internal void Place( SceneTraceResult floor, float lifetime )
	{
		Point = floor.HitPosition;
		Normal = floor.Normal;
		Lifetime = lifetime;
		Ends = lifetime;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost )
			return;

		var player = PlayerObject?.GetComponent<Player>();
		if ( Remaining <= 0 || !player.IsValid() || player.Health <= 0
			|| player.GetComponent<PlayerInventory>()?.Weapons.OfType<RecallWeapon>().Any() != true )
			GameObject.Destroy();
	}
}
