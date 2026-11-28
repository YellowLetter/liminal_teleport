using System;
using Sandbox;

internal sealed class LiminalLanding
{
	internal Vector3 Point;
	internal Vector3 Normal;
	internal Vector3 Feet;
	internal bool HasFloor;

	internal LiminalLanding( Vector3 point, Vector3 normal, Vector3 feet, bool hasFloor = true )
	{
		Point = point;
		Normal = normal;
		Feet = feet;
		HasFloor = hasFloor;
	}
}

[Hide]
public class LiminalTeleportWeapon : BaseSandboxWeapon
{
	private const string StockArmsPath = "weapons/shared/first_person/v_first_person_arms_human.vmdl";

	// Stable across instances of the same weapon, including pickup and replacement.
	protected virtual string TeleportId => "";
	protected virtual float MaxDistance => 0f;
	protected virtual float CooldownSeconds => 0f;
	protected virtual bool RequiresLandingSight => true;
	protected virtual SceneTraceResult FindGround( Player player, SceneTrace trace, float range ) => default;
	protected Player WeaponPlayer => GetComponentInParent<Player>( true );
	public bool ShowWeaponHud( Player player ) => IsEquippedBy( player );
	public virtual string HudHint() => "";
	public virtual string HudStatus() => "";
	public virtual float HudFlash() => 0f;
	public virtual Color HudFlashColor() => Color.White;

	public virtual void OnTeleported() { }
	public virtual void OnTeleportAccepted( Vector3 departure, Vector3 destination ) { }

	protected override void OnAwake()
	{
		base.OnAwake();

		var pickupRenderer = DroppedGameObject?.GetComponent<SkinnedModelRenderer>( true );
		if ( pickupRenderer.IsValid() )
		{
			// Resolve shared game content locally so the prefab doesn't pull it into the Workshop upload.
			pickupRenderer.Model = Model.Load( StockArmsPath );
			pickupRenderer.Sequence.Name = "Punching_Pose";
		}
	}

	protected void CreateHandViewModel( string name )
	{
		if ( (Networking.IsHost && Networking.IsDedicatedServer) || WeaponPlayer is not { IsLocalPlayer: true } || ViewModel.IsValid() )
			return;

		// Load the arms from Sandbox content on the client that renders them.
		var arms = new GameObject( GameObject, false, name );
		arms.NetworkMode = NetworkMode.Never;
		arms.Flags |= GameObjectFlags.NotSaved;
		arms.Tags.Add( "firstperson" );

		var renderer = arms.AddComponent<SkinnedModelRenderer>();
		renderer.Model = Model.Load( StockArmsPath );
		renderer.BodyGroups = 21UL;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = false;
		renderer.RenderOptions.Overlay = true;
		renderer.UseAnimGraph = false;

		var hands = arms.AddComponent<LiminalBlinkViewModel>();
		hands.Renderer = renderer;
		hands.MovementBob = true;

		ViewModel = arms;
		arms.Enabled = true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	public static void PlayTeleportSounds( Vector3 departure, Vector3 destination )
	{
		if ( (Networking.IsHost && Networking.IsDedicatedServer) )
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

	private LiminalTeleportCooldown GetCooldown( Player player )
	{
		foreach ( var state in Scene.GetAllComponents<LiminalTeleportCooldown>() )
		{
			if ( state.PlayerObject == player.GameObject && state.WeaponId == TeleportId )
				return state;
		}

		return null;
	}

	protected float CooldownRemaining( Player player ) => GetCooldown( player )?.Remaining ?? 0f;
	protected float CooldownDuration( Player player ) => GetCooldown( player )?.Duration ?? 0f;
	protected float CooldownElapsed( Player player ) => GetCooldown( player )?.Elapsed ?? float.MaxValue;

	protected bool IsCoolingDown( Player player ) => CooldownRemaining( player ) > 0f;

	public override bool CanPrimaryAttack()
	{
		var owner = WeaponPlayer;
		return base.CanPrimaryAttack() && IsEquippedBy( owner ) && !IsCoolingDown( owner );
	}

	public override bool CanSecondaryAttack() => false;
	public override bool CanControl( Player player ) => false;

	public override void PrimaryAttack() => RequestTeleport();

	// Inherited script methods use object for script-defined result types.
	protected object FindLanding( Player player, float range )
	{
		var trace = LandingTrace( player );
		var ground = FindGround( player, trace, range );
		if ( !RequiresLandingSight )
			return ValidateGround( player, trace, range, ground, null );

		return ValidateLanding( player, trace, range, ground, null )
			?? FindAlternateLanding( player, trace, range, ground );
	}

	protected SceneTrace LandingTrace( Player player ) => Scene.Trace.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" );

	protected virtual object FindAlternateLanding( Player player, SceneTrace trace, float range, SceneTraceResult aimedSurface )
	{
		return null;
	}

	protected object ValidateLanding( Player player, SceneTrace trace, float range, SceneTraceResult ground, Vector3? visibleEntry )
	{
		return ValidateGround( player, trace, range, ground, visibleEntry ?? ground.HitPosition + ground.Normal * 0.5f );
	}

	protected object ValidateGround( Player player, SceneTrace trace, float range, SceneTraceResult ground, Vector3? sightTarget )
	{
		if ( !ground.Hit || ground.StartedSolid || ground.Normal.z < 0.7071f )
			return null;
		if ( ground.GameObject.IsValid() && (ground.GameObject.GetComponentInParent<Player>( true ).IsValid()
			|| ground.GameObject.Root.Tags.Has( "npc" )) )
			return null;

		var feet = player.Controller.WorldPosition;
		if ( (ground.HitPosition - feet).LengthSquared > range * range )
			return null;

		if ( sightTarget.HasValue )
		{
			Vector3 target = sightTarget.Value;
			var sight = trace.Ray( player.EyeTransform.Position, target ).Run();
			if ( sight.Hit || sight.StartedSolid )
				return null;
		}

		var body = player.Controller.BodyBox( 1, 1 );
		// Lift the feet enough for the uphill edge of the hull to clear the floor plane.
		float slopeLift = (MathF.Abs( ground.Normal.x ) * body.Size.x + MathF.Abs( ground.Normal.y ) * body.Size.y)
			/ (2 * ground.Normal.z);
		var destination = ground.HitPosition + Vector3.Up * (0.5f + slopeLift);
		if ( (destination - feet).LengthSquared > range * range )
			return null;

		var clearance = trace.Box( body, destination, destination + Vector3.Up * 0.125f ).Run();
		if ( clearance.Hit || clearance.StartedSolid )
			return null;

		return new LiminalLanding( ground.HitPosition, ground.Normal, destination );
	}

	[Rpc.Host]
	private void RequestTeleport()
	{
		var player = WeaponPlayer;
		var caller = Rpc.Caller;
		if ( !IsEquippedBy( player ) || player.Network.Owner != caller )
			return;

		var cooldown = GetCooldown( player );
		if ( cooldown.IsValid() && cooldown.Remaining > 0 )
			return;

		var landing = (LiminalLanding)FindLanding( player, MaxDistance );
		if ( landing is null )
			return;

		if ( !cooldown.IsValid() )
		{
			var stateObject = Scene.CreateObject();
			stateObject.Name = "Teleport cooldown";
			stateObject.Flags |= GameObjectFlags.NotSaved;
			cooldown = stateObject.AddComponent<LiminalTeleportCooldown>();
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
			LiminalTeleportWeapon.ApplyTeleport( player.GameObject, landing.Feet );

		OnTeleportAccepted( departure, landing.Feet );
	}

	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	public static void ApplyTeleport( GameObject playerObject, Vector3 destination )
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
		if ( player.GetComponent<PlayerInventory>()?.ActiveWeapon is LiminalTeleportWeapon weapon )
			weapon.OnTeleported();
	}
}

[Title( "Blink" ), Category( "Liminal Teleport" )]
public sealed class LiminalBlinkWeapon : LiminalTeleportWeapon
{
	private const string RightHandIk = "hand_right";
	private const float FlickSeconds = 0.1f;
	private LiminalBlinkMarker _marker;
	private SkinnedModelRenderer _posedBody;
	private TimeSince _timeSinceFlash = 1f;

	protected override string TeleportId => "blink";
	protected override float MaxDistance => LiminalSettings.BlinkRange();
	protected override float CooldownSeconds => LiminalSettings.BlinkDelay();

	protected override void CreateViewModel() => CreateHandViewModel( "Blink viewmodel" );

	protected override SceneTraceResult FindGround( Player player, SceneTrace trace, float range )
	{
		var eye = player.EyeTransform;
		return trace.Ray( eye.Position, eye.Position + eye.Forward * range ).Run();
	}

	protected override object FindAlternateLanding( Player player, SceneTrace trace, float range, SceneTraceResult face )
	{
		var eye = player.EyeTransform;
		var origin = player.Controller.WorldPosition;
		var hullCenter = Vector3.Up * (player.Controller.CurrentHeight * 0.5f);
		var body = player.Controller.BodyBox( 1, 1 );

		if ( !face.StartedSolid && eye.Forward.z >= -0.08f )
		{
			var ledge = FindAimedLedge( player, trace, range, body, face );
			if ( ledge is not null )
				return ledge;
		}

		// If the aim ray ends in open air, the player can arrive at the range limit and fall.
		if ( !face.Hit && !face.StartedSolid )
		{
			var airFeet = origin + eye.Forward * range;
			var eyeEnd = eye.Position + eye.Forward * range;
			var below = trace.Ray( eyeEnd, eyeEnd + Vector3.Down * 2048f ).Run();
			var airLanding = FindAirLanding( player, trace, range, body, hullCenter, airFeet, below );
			if ( airLanding is not null )
				return airLanding;

			// The eye ray can clear the floor while the player's feet would be
			// underground. Resolve that gap using the floor below the aim endpoint.
			if ( eye.Forward.z < 0 && below.Hit && below.Normal.z >= 0.7071f
				&& below.HitPosition.z >= airFeet.z - 0.5f )
				return FindRangeFloor( player, trace, range, below.HitPosition );

			return null;
		}

		if ( face.Hit && !face.StartedSolid && face.Normal.z >= 0.7071f
			&& face.HitPosition.Distance( origin ) >= range - 1f )
			return FindRangeFloor( player, trace, range, face.HitPosition );

		if ( !face.Hit || face.StartedSolid || MathF.Abs( face.Normal.z ) > 0.25f )
			return null;

		var outward = face.Normal.WithZ( 0 ).Normal;
		float inset = (MathF.Abs( outward.x ) * body.Size.x + MathF.Abs( outward.y ) * body.Size.y) * 0.5f + 4f;
		var exterior = face.HitPosition + outward * (inset + 2f);

		var feet = exterior - hullCenter;
		var floor = trace.Ray( exterior, exterior + Vector3.Down * 2048f ).Run();
		return FindAirLanding( player, trace, range, body, hullCenter, feet, floor );
	}

	private object FindAimedLedge( Player player, SceneTrace trace, float range, BBox body, SceneTraceResult face )
	{
		var faceLanding = FindLedgeAtFace( player, trace, range, body, face );
		if ( faceLanding is not null )
			return faceLanding;

		var eye = player.EyeTransform;
		var forward = eye.Forward;
		var lower = -eye.Rotation.Up * 0.035f;
		var side = eye.Rotation.Right * 0.025f;
		// Probe just below and beside the crosshair for a lip the center ray skimmed.
		Vector3[] offsets = new Vector3[] { lower, side, -side, lower + side, lower - side };
		float furthest = face.Hit ? MathF.Min( range, face.Distance + 24f ) : range;

		foreach ( var offset in offsets )
		{
			var direction = (forward + offset).Normal;
			var hint = trace.Ray( eye.Position, eye.Position + direction * furthest ).Run();
			if ( !hint.Hit || hint.StartedSolid || hint.HitPosition.z < player.Controller.WorldPosition.z + 16f )
				continue;

			var landing = ValidateLanding( player, trace, range, hint, null )
				?? FindLedgeAtFace( player, trace, range, body, hint );
			if ( landing is not null )
				return landing;
		}

		return null;
	}

	private object FindLedgeAtFace( Player player, SceneTrace trace, float range, BBox body, SceneTraceResult face )
	{
		if ( !face.Hit || face.StartedSolid || MathF.Abs( face.Normal.z ) > 0.25f
			|| face.HitPosition.z < player.Controller.WorldPosition.z + 8f )
			return null;

		var outward = face.Normal.WithZ( 0 ).Normal;
		float inset = (MathF.Abs( outward.x ) * body.Size.x + MathF.Abs( outward.y ) * body.Size.y) * 0.5f + 4f;
		var exterior = face.HitPosition + outward * (inset + 2f);
		return FindLedge( player, trace, range, body, exterior, outward * (2f * inset + 2f) );
	}

	private object FindRangeFloor( Player player, SceneTrace trace, float range, Vector3 floorPoint )
	{
		var origin = player.Controller.WorldPosition;
		var towardFloor = floorPoint - origin;
		var atLimit = origin + towardFloor.Normal * MathF.Min( towardFloor.Length, range - 0.25f );
		var floor = trace.Ray( atLimit + Vector3.Up * 8f, atLimit + Vector3.Down * 8f ).Run();
		return ValidateLanding( player, trace, range, floor, null );
	}

	private static object FindAirLanding( Player player, SceneTrace trace, float range, BBox body, Vector3 hullCenter, Vector3 feet,
		SceneTraceResult floor )
	{
		if ( (feet - player.Controller.WorldPosition).Length > range + 0.001f )
			return null;
		var sight = trace.Ray( player.EyeTransform.Position, feet + hullCenter ).Run();
		var clearance = trace.Box( body, feet, feet + Vector3.Up * 0.125f ).Run();
		if ( sight.Hit || sight.StartedSolid || clearance.Hit || clearance.StartedSolid )
			return null;

		return new LiminalLanding( floor.HitPosition, floor.Normal, feet, floor.Hit && !floor.StartedSolid && floor.Normal.z >= 0.7071f );
	}

	private object FindLedge( Player player, SceneTrace trace, float range, BBox body, Vector3 exterior, Vector3 acrossLip )
	{
		for ( float rise = 4f; rise <= 100f; rise += 4f )
		{
			var entry = exterior + Vector3.Up * rise;
			var inside = entry - acrossLip;
			var crossing = trace.Box( body, entry, inside ).Run();
			if ( crossing.Hit || crossing.StartedSolid )
				continue;

			var top = trace.Ray( inside + Vector3.Up * 0.5f, inside + Vector3.Down * 8f ).Run();
			var landing = (LiminalLanding)ValidateLanding( player, trace, range, top, entry );
			if ( landing is null )
				continue;

			// The body must fit as it settles from the lip onto the roof as well.
			var settle = trace.Box( body, inside, landing.Feet ).Run();
			if ( !settle.Hit && !settle.StartedSolid )
				return landing;
		}

		return null;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( (Networking.IsHost && Networking.IsDedicatedServer) )
			return;

		var player = WeaponPlayer;
		if ( !IsEquippedBy( player ) )
		{
			ClearPresentation();
			return;
		}

		float remaining = CooldownRemaining( player );
		float flip = GetFlip( CooldownDuration( player ), remaining );
		PosePlayerHand( player, flip );
		ViewModel?.GetComponent<LiminalBlinkViewModel>()?.Pose( flip );

		var landing = player.IsLocalPlayer && remaining <= 0 && !SpawnMenuHost.IsOpen
			? (LiminalLanding)FindLanding( player, MaxDistance ) : null;
		if ( landing is not null )
		{
			_marker ??= new LiminalBlinkMarker( Scene );
			_marker.Show( landing.Point, landing.Normal, landing.HasFloor,
				landing.Feet + Vector3.Up * (player.Controller.CurrentHeight * 0.5f) );
		}
		else
		{
			_marker?.Hide();
		}
	}

	public override void OnTeleported() => _timeSinceFlash = 0;

	public override void OnTeleportAccepted( Vector3 departure, Vector3 destination ) => LiminalTeleportWeapon.PlayTeleportSounds( departure, destination );

	public override string HudHint() => "Left-click · Blink";

	public override string HudStatus()
	{
		float remaining = CooldownRemaining( WeaponPlayer );
		return remaining > 0f ? $"Cooling down · {MathF.Ceiling( remaining )}s" : "";
	}

	public override float HudFlash()
	{
		float fade = 1f - Math.Clamp( (float)_timeSinceFlash / 0.18f, 0f, 1f );
		return 0.36f * fade * fade;
	}

	private static float GetFlip( float duration, float remaining )
	{
		if ( remaining <= 0 )
			return 0;

		float elapsed = MathF.Max( 0, duration - remaining );
		float phase = elapsed < FlickSeconds
			? elapsed / FlickSeconds
			: remaining / MathF.Max( 0.01f, duration - FlickSeconds );
		phase = Math.Clamp( phase, 0, 1 );
		return phase * phase * (3 - 2 * phase);
	}

	private void PosePlayerHand( Player player, float flip )
	{
		var body = player.Body?.GetComponent<SkinnedModelRenderer>();
		if ( _posedBody != body )
			ClearBodyPose();
		if ( !body.IsValid() )
			return;

		var palmRotation = LiminalBlinkViewModel.FindPalmRotation( body.Model );
		if ( !palmRotation.HasValue )
			return;

		var palmToHand = palmRotation.Value;
		var facing = Rotation.FromYaw( body.WorldRotation.Yaw() );
		var forward = facing * new Vector3( 0.94f, -0.20f, 0.12f ).Normal;
		var palm = Rotation.FromAxis( forward, -180 * flip ) * Vector3.Up;
		var handRotation = Rotation.LookAt( forward, palm ) * palmToHand;
		var offset = new Vector3( 16f + 4f * flip, -13f, player.Controller.CurrentHeight * 0.68f - 3f * flip );
		var handPosition = player.Controller.WorldPosition + facing * offset;
		var target = body.WorldTransform.ToLocal( new Transform( handPosition, handRotation ) );

		// The Human animation graph uses this same model-space target for vehicle hands.
		body.Animation.Parameters.TrySet( $"ik.{RightHandIk}", target );
		body.Animation.Parameters.TrySet( $"ik.{RightHandIk}.enabled", true );
		_posedBody = body;
	}

	private void ClearBodyPose()
	{
		if ( _posedBody.IsValid() )
			_posedBody.Animation.Parameters.TrySet( $"ik.{RightHandIk}.enabled", false );
		_posedBody = null;
	}

	private void ClearPresentation()
	{
		ClearBodyPose();
		_marker?.Hide();
	}

	protected override void OnDisabled()
	{
		ClearPresentation();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		ClearBodyPose();
		_marker?.Destroy();
		base.OnDestroy();
	}
}

[Title( "Recall" ), Category( "Liminal Teleport" )]
public sealed class LiminalRecallWeapon : LiminalTeleportWeapon
{
	private static readonly Color Amber = new( 1f, 0.66f, 0.26f );
	private LiminalBlinkMarker _marker;
	private SkinnedModelRenderer _posedBody;
	private TimeSince _timeSinceReturn = 10f;

	protected override string TeleportId => "recall";
	protected override float MaxDistance => LiminalSettings.RecallRange();
	protected override float CooldownSeconds => LiminalSettings.RecallDelay();
	protected override void CreateViewModel() => CreateHandViewModel( "Recall viewmodel" );

	private LiminalRecallAnchor GetAnchor( Player player )
	{
		foreach ( var anchor in Scene.GetAllComponents<LiminalRecallAnchor>() )
		{
			if ( anchor.PlayerObject == player.GameObject && anchor.Remaining > 0 )
				return anchor;
		}

		return null;
	}

	public override bool CanSecondaryAttack() => IsEquippedBy( WeaponPlayer ) && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => RequestAnchor();

	[Rpc.Host]
	private void RequestAnchor()
	{
		var player = WeaponPlayer;
		if ( !IsEquippedBy( player ) || player.Network.Owner != Rpc.Caller || !player.Controller.IsOnGround )
			return;
		float lifetime = LiminalSettings.RecallLifetime();

		var trace = LandingTrace( player );
		var feet = player.Controller.WorldPosition;
		var support = ProbeSupport( trace, feet );
		if ( !IsStableFloor( support ) || ValidateGround( player, trace, 32f, support, null ) is null )
			return;

		var anchor = GetAnchor( player );
		if ( anchor.IsValid() )
		{
			anchor.Place( support, lifetime );
			return;
		}

		var state = Scene.CreateObject();
		state.Name = "Recall anchor state";
		state.Flags |= GameObjectFlags.NotSaved;
		anchor = state.AddComponent<LiminalRecallAnchor>();
		anchor.PlayerObject = player.GameObject;
		anchor.Place( support, lifetime );
		state.NetworkSpawn( new NetworkSpawnOptions { AlwaysTransmit = true } );
	}

	protected override SceneTraceResult FindGround( Player player, SceneTrace trace, float range )
	{
		var anchor = GetAnchor( player );
		if ( !anchor.IsValid() )
			return default;

		var floor = ProbeSupport( trace, anchor.Point );
		return IsStableFloor( floor ) && MathF.Abs( floor.HitPosition.z - anchor.Point.z ) <= 1f ? floor : default;
	}

	protected override bool RequiresLandingSight => false;

	private static SceneTraceResult ProbeSupport( SceneTrace trace, Vector3 point )
		=> trace.Ray( point + Vector3.Up * 4f, point + Vector3.Down * 12f ).Run();

	private static bool IsStableFloor( SceneTraceResult floor )
		=> floor.Hit && !floor.StartedSolid && floor.Normal.z >= 0.7071f
			&& ( !floor.GameObject.IsValid() || !floor.GameObject.GetComponentInParent<Rigidbody>( true ).IsValid() );

	public override void OnTeleportAccepted( Vector3 departure, Vector3 destination )
	{
		GetAnchor( WeaponPlayer )?.GameObject.Destroy();
		LiminalTeleportWeapon.PlayTeleportSounds( departure, destination );
	}

	public override void OnTeleported() => _timeSinceReturn = 0;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( (Networking.IsHost && Networking.IsDedicatedServer) )
			return;

		var player = WeaponPlayer;
		if ( !IsEquippedBy( player ) )
		{
			ClearBodyPose();
			_marker?.Hide();
			return;
		}

		var anchor = GetAnchor( player );
		float placement = anchor.IsValid() ? Squeeze( anchor.Lifetime - anchor.Remaining ) : 0;
		float recall = Squeeze( CooldownElapsed( player ) );
		float squeeze = MathF.Max( placement, recall );
		PoseBody( player, squeeze );
		ViewModel?.GetComponent<LiminalBlinkViewModel>()?.Pose( 0, squeeze );

		if ( player.IsLocalPlayer && anchor.IsValid() && !SpawnMenuHost.IsOpen )
		{
			_marker ??= new LiminalBlinkMarker( Scene, "Recall", Amber );
			_marker.ShowAnchor( anchor.Point, anchor.Normal );
		}
		else
		{
			_marker?.Hide();
		}
	}

	private static float Squeeze( float elapsed )
	{
		float phase = Math.Clamp( MathF.Min( elapsed / 0.09f, (0.42f - elapsed) / 0.25f ), 0f, 1f );
		return phase * phase * (3f - 2f * phase);
	}

	private void PoseBody( Player player, float squeeze )
	{
		var body = player.Body?.GetComponent<SkinnedModelRenderer>();
		if ( _posedBody != body )
			ClearBodyPose();
		if ( !body.IsValid() )
			return;

		var palmRotation = LiminalBlinkViewModel.FindPalmRotation( body.Model );
		if ( !palmRotation.HasValue )
			return;

		var palmToHand = palmRotation.Value;

		var facing = Rotation.FromYaw( body.WorldRotation.Yaw() );
		var forward = facing * new Vector3( 1f, -0.06f, 0.16f ).Normal;
		var palm = Rotation.FromAxis( forward, -42f - 16f * squeeze ) * Vector3.Up;
		var offset = new Vector3( 20f - 2.2f * squeeze, -16f, player.Controller.CurrentHeight * 0.63f - squeeze );
		var hand = new Transform( player.Controller.WorldPosition + facing * offset, Rotation.LookAt( forward, palm ) * palmToHand );
		body.Animation.Parameters.TrySet( "holdtype", squeeze > 0.2f ? "melee_punch" : "none" );
		body.Animation.Parameters.TrySet( "holdtype_handedness", "RH" );
		body.Animation.Parameters.TrySet( "ik.hand_right", body.WorldTransform.ToLocal( hand ) );
		body.Animation.Parameters.TrySet( "ik.hand_right.enabled", true );
		_posedBody = body;
	}

	private void ClearBodyPose()
	{
		if ( _posedBody.IsValid() )
		{
			_posedBody.Animation.Parameters.TrySet( "holdtype", "none" );
			_posedBody.Animation.Parameters.TrySet( "ik.hand_right.enabled", false );
		}
		_posedBody = null;
	}

	public override string HudHint() => "Right-click · Place anchor\nLeft-click · Recall";

	public override Color HudFlashColor() => Amber;

	public override float HudFlash()
	{
		float fade = 1f - Math.Clamp( (float)_timeSinceReturn / 0.22f, 0f, 1f );
		return 0.33f * fade * fade;
	}

	public override string HudStatus()
	{
		var player = WeaponPlayer;
		var anchor = GetAnchor( player );
		float remaining = CooldownRemaining( player );
		if ( !anchor.IsValid() )
			return remaining > 0 ? $"No anchor · Cooling down {MathF.Ceiling( remaining )}s" : "No anchor";

		string expiry = $"Anchor expires in {MathF.Ceiling( anchor.Remaining )}s";
		if ( remaining > 0 )
			return $"{expiry} · Cooling down {MathF.Ceiling( remaining )}s";
		if ( player.Controller.WorldPosition.Distance( anchor.Point ) > MaxDistance )
			return $"{expiry} · Out of range";
		return FindLanding( player, MaxDistance ) is not null ? expiry : $"{expiry} · Blocked";
	}

	protected override void OnDisabled()
	{
		ClearBodyPose();
		_marker?.Hide();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		ClearBodyPose();
		_marker?.Destroy();
		base.OnDestroy();
	}
}
