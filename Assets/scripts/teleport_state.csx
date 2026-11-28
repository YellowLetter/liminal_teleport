using System;
using Sandbox;

public static class LiminalSettings
{
	public static LiminalTeleportServerSettings Find( Scene scene )
	{
		foreach ( var settings in scene.GetAllComponents<LiminalTeleportServerSettings>() )
			return settings;

		return null;
	}

	public static float BlinkRange() => Find( Game.ActiveScene )?.BlinkDistance ?? 600f;
	public static float BlinkDelay() => Find( Game.ActiveScene )?.BlinkCooldown ?? 2f;
	public static float RecallRange() => Find( Game.ActiveScene )?.RecallDistance ?? 2048f;
	public static float RecallDelay() => Find( Game.ActiveScene )?.RecallCooldown ?? 5f;
	public static float RecallLifetime() => Find( Game.ActiveScene )?.AnchorLifetime ?? 30f;

	public static void Save( float blinkDistance, float blinkCooldown, float recallDistance, float recallCooldown, float anchorLifetime )
	{
		var settings = Find( Game.ActiveScene );
		if ( settings.IsValid() )
			settings.Apply( blinkDistance, blinkCooldown, recallDistance, recallCooldown, anchorLifetime );
	}
}

[Hide]
public sealed class LiminalTeleportServerSettings : Component
{
	[Sync( SyncFlags.FromHost )] public float BlinkDistance { get; private set; } = 600f;
	[Sync( SyncFlags.FromHost )] public float BlinkCooldown { get; private set; } = 2f;
	[Sync( SyncFlags.FromHost )] public float RecallDistance { get; private set; } = 2048f;
	[Sync( SyncFlags.FromHost )] public float RecallCooldown { get; private set; } = 5f;
	[Sync( SyncFlags.FromHost )] public float AnchorLifetime { get; private set; } = 30f;

	[Rpc.Host]
	public void Apply( float blinkDistance, float blinkCooldown, float recallDistance, float recallCooldown, float anchorLifetime )
	{
		if ( !Networking.IsHost || !Permissions.Has( Rpc.Caller, Permissions.Admin ) )
			return;

		if ( !float.IsFinite( blinkDistance ) || !float.IsFinite( blinkCooldown )
			|| !float.IsFinite( recallDistance ) || !float.IsFinite( recallCooldown ) || !float.IsFinite( anchorLifetime ) )
			return;

		BlinkDistance = Math.Clamp( MathF.Round( blinkDistance ), 64f, 2048f );
		BlinkCooldown = Math.Clamp( blinkCooldown, 0.25f, 15f );
		RecallDistance = Math.Clamp( MathF.Round( recallDistance ), 64f, 8192f );
		RecallCooldown = Math.Clamp( recallCooldown, 0.25f, 30f );
		AnchorLifetime = Math.Clamp( MathF.Round( anchorLifetime ), 5f, 120f );
	}
}

[Hide]
public sealed class LiminalTeleportCooldown : Component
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

[Hide]
public sealed class LiminalRecallAnchor : Component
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

	private bool HasRecall( Player player )
	{
		var inventory = player.GetComponent<PlayerInventory>();
		if ( !inventory.IsValid() )
			return false;

		foreach ( var weapon in inventory.Weapons )
		{
			if ( weapon.Tags.Has( "liminal_recall" ) )
				return true;
		}

		return false;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost )
			return;

		var player = PlayerObject?.GetComponent<Player>();
		if ( Remaining <= 0 || !player.IsValid() || player.Health <= 0
			|| !HasRecall( player ) )
			GameObject.Destroy();
	}
}
