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

	protected void CreateHandViewModel( string name )
	{
		if ( Application.IsDedicatedServer || Owner is not { IsLocalPlayer: true } || ViewModel.IsValid() )
			return;

		// Local clients can use the stock arms even when the host is running an unpublished addon.
		var arms = new GameObject( GameObject, false, name );
		arms.NetworkMode = NetworkMode.Never;
		arms.Flags |= GameObjectFlags.NotSaved;
		arms.Tags.Add( "firstperson" );

		var renderer = arms.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( "weapons/shared/first_person/v_first_person_arms_human.vmdl" );
		renderer.BodyGroups = 21;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.UseAnimGraph = false;

		var hands = arms.AddComponent<BlinkViewModel>();
		hands.Renderer = renderer;
		hands.MovementBob = true;

		ViewModel = arms;
		arms.Enabled = true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	protected static void PlayTeleportSounds( Vector3 departure, Vector3 destination )
	{
		if ( Application.IsDedicatedServer )
			return;

		const string sound = "weapons/blink/blink_teleport.sound";
		Sound.Play( sound, departure );
		Sound.Play( sound, destination );
	}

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

	protected virtual bool TryFindLanding( Player player, out Landing landing )
	{
		var trace = LandingTrace( player );
		float range = MaxDistance;
		var ground = FindGround( player, trace, range );
		return TryValidateLanding( player, trace, range, ground, null, out landing )
			|| TryFindAlternateLanding( player, trace, range, ground, out landing );
	}

	protected SceneTrace LandingTrace( Player player ) => Scene.Trace.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" );

	protected virtual bool TryFindAlternateLanding( Player player, SceneTrace trace, float range, SceneTraceResult aimedSurface, out Landing landing )
	{
		landing = default;
		return false;
	}

	protected bool TryValidateLanding( Player player, SceneTrace trace, float range, SceneTraceResult ground, Vector3? visibleEntry, out Landing landing )
	{
		return TryValidateGround( player, trace, range, ground, visibleEntry ?? ground.HitPosition + ground.Normal * 0.5f, out landing );
	}

	protected bool TryValidateGround( Player player, SceneTrace trace, float range, SceneTraceResult ground, Vector3? sightTarget, out Landing landing )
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

		if ( sightTarget is { } target )
		{
			var sight = trace.Ray( player.EyeTransform.Position, target ).Run();
			if ( sight.Hit || sight.StartedSolid )
				return false;
		}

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
		var caller = Rpc.Caller;
		if ( !IsEquippedBy( player ) || player.Network.Owner != caller )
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

		var departure = player.WorldPosition;
		using ( Rpc.FilterInclude( caller ) )
			ApplyTeleport( player.GameObject, landing.Feet );

		OnTeleportAccepted( departure, landing.Feet );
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
