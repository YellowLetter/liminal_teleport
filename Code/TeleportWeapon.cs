using System;
using System.Linq;
using Sandbox;

namespace LiminalTeleport;

public abstract class TeleportWeapon : BaseSandboxWeapon
{
	protected readonly record struct Landing( Vector3 Point, Vector3 Normal, Vector3 Feet, bool HasFloor = true );

	// Stable across instances of the same weapon, including pickup and replacement.
	protected abstract string TeleportId { get; }
	protected abstract float MaxDistance { get; }
	protected abstract float CooldownSeconds { get; }
	protected abstract SceneTraceResult FindGround( Player player, SceneTrace trace, float range );
	protected virtual void OnTeleported() { }
	protected virtual void OnTeleportAccepted( Vector3 departure, Vector3 destination ) { }

	protected bool IsEquippedBy( Player player )
	{
		return player.IsValid() && player.Health > 0 && player.Controller.IsValid()
			&& !player.IsNoclipping && !player.IsSeated && !player.IsDriving
			&& player.GetComponent<PlayerInventory>()?.ActiveWeapon == this;
	}

	protected TeleportCooldown GetCooldown( Player player )
	{
		return Scene.GetAllComponents<TeleportCooldown>()
			.FirstOrDefault( state => state.PlayerObject == player.GameObject && state.WeaponId == TeleportId );
	}

	protected bool IsCoolingDown( Player player ) => GetCooldown( player )?.Remaining > 0;

	public override bool CanPrimaryAttack()
	{
		var owner = Owner;
		return base.CanPrimaryAttack() && IsEquippedBy( owner ) && !IsCoolingDown( owner );
	}

	public override bool CanSecondaryAttack() => false;
	public override bool CanControl( Player player ) => false;

	public override void PrimaryAttack() => RequestTeleport();

	protected bool TryFindLanding( Player player, out Landing landing )
	{
		landing = default;
		var trace = Scene.Trace.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" );
		float range = MaxDistance;
		var ground = FindGround( player, trace, range );
		return TryValidateLanding( player, trace, range, ground, null, out landing )
			|| TryFindAlternateLanding( player, trace, range, ground, out landing );
	}

	protected virtual bool TryFindAlternateLanding( Player player, SceneTrace trace, float range, SceneTraceResult aimedSurface, out Landing landing )
	{
		landing = default;
		return false;
	}

	protected bool TryValidateLanding( Player player, SceneTrace trace, float range, SceneTraceResult ground, Vector3? visibleEntry, out Landing landing )
	{
		landing = default;
		if ( !ground.Hit || ground.StartedSolid || ground.Normal.z < 0.7071f )
			return false;
		if ( ground.GameObject.IsValid() && (ground.GameObject.GetComponentInParent<Player>( true ).IsValid()
			|| ground.GameObject.Root.Tags.Has( "npc" )) )
			return false;

		var feet = player.Controller.WorldPosition;
		if ( (ground.HitPosition - feet).LengthSquared > range * range )
			return false;

		var sight = trace.Ray( player.EyeTransform.Position, visibleEntry ?? ground.HitPosition + ground.Normal * 0.5f ).Run();
		if ( sight.Hit || sight.StartedSolid )
			return false;

		var body = player.Controller.BodyBox( 1, 1 );
		// Lift the feet enough for the uphill edge of the hull to clear the floor plane.
		float slopeLift = (MathF.Abs( ground.Normal.x ) * body.Size.x + MathF.Abs( ground.Normal.y ) * body.Size.y)
			/ (2 * ground.Normal.z);
		var destination = ground.HitPosition + Vector3.Up * (0.5f + slopeLift);
		if ( (destination - feet).LengthSquared > range * range )
			return false;

		var clearance = trace.Box( body, destination, destination + Vector3.Up * 0.125f ).Run();
		if ( clearance.Hit || clearance.StartedSolid )
			return false;

		landing = new( ground.HitPosition, ground.Normal, destination );
		return true;
	}

	[Rpc.Host]
	private void RequestTeleport()
	{
		var player = Owner;
		if ( !IsEquippedBy( player ) || player.Network.Owner != Rpc.Caller )
			return;

		var cooldown = GetCooldown( player );
		if ( (cooldown.IsValid() && cooldown.Remaining > 0) || !TryFindLanding( player, out var landing ) )
			return;

		if ( !cooldown.IsValid() )
		{
			var stateObject = Scene.CreateObject();
			stateObject.Name = "Teleport cooldown";
			stateObject.Flags |= GameObjectFlags.NotSaved;
			cooldown = stateObject.AddComponent<TeleportCooldown>();
			cooldown.PlayerObject = player.GameObject;
			cooldown.WeaponId = TeleportId;
			cooldown.Begin( CooldownSeconds );
			stateObject.NetworkSpawn( new NetworkSpawnOptions { AlwaysTransmit = true } );
		}
		else
		{
			cooldown.Begin( CooldownSeconds );
		}

		OnTeleportAccepted( player.WorldPosition, landing.Feet );
		using ( Rpc.FilterInclude( Rpc.Caller ) )
			ApplyTeleport( player.GameObject, landing.Feet );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	private static void ApplyTeleport( GameObject playerObject, Vector3 destination )
	{
		var player = playerObject?.GetComponent<Player>();
		if ( !player.IsValid() || !player.IsLocalPlayer || player.Health <= 0 || !player.Controller.IsValid() )
			return;

		var controller = player.Controller;
		controller.WorldPosition = destination;
		if ( controller.Body.IsValid() )
		{
			controller.Body.Velocity = Vector3.Zero;
			controller.Body.AngularVelocity = Vector3.Zero;
		}
		controller.Transform.ClearInterpolation();
		if ( player.GetComponent<PlayerInventory>()?.ActiveWeapon is TeleportWeapon weapon )
			weapon.OnTeleported();
	}
}
