using System;
using Sandbox;

namespace LiminalTeleport;

public sealed class TeleportCooldown : Component
{
	[Sync( SyncFlags.FromHost )] internal GameObject PlayerObject { get; set; }
	[Sync( SyncFlags.FromHost )] internal string WeaponId { get; set; }
	[Sync( SyncFlags.FromHost )] internal float Duration { get; private set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil Ends { get; set; }

	internal float Remaining => MathF.Max( 0, Ends.Relative );
	internal float Elapsed => Duration - Ends.Relative;

	internal void Begin( float duration )
	{
		Duration = duration;
		Ends = duration;
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && !PlayerObject.IsValid() )
			GameObject.Destroy();
	}
}
