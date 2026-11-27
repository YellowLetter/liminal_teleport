using System;
using System.Linq;
using Sandbox;

namespace LiminalTeleport;

[Title( "Recall" ), Category( "Liminal Teleport" )]
public sealed class RecallWeapon : TeleportWeapon
{
	private static readonly Color Amber = new( 1f, 0.66f, 0.26f );
	private BlinkMarker _marker;
	private SkinnedModelRenderer _posedBody;
	private TimeSince _timeSinceReturn = 10f;

	protected override string TeleportId => "recall";
	protected override float MaxDistance => RecallSettings.Distance;
	protected override float CooldownSeconds => RecallSettings.Cooldown;
	protected override void CreateViewModel() => CreateHandViewModel( "Recall viewmodel" );

	private RecallAnchor GetAnchor( Player player )
	{
		return Scene.GetAllComponents<RecallAnchor>().FirstOrDefault( a => a.PlayerObject == player.GameObject && a.Remaining > 0 );
	}

	public override bool CanSecondaryAttack() => IsEquippedBy( Owner ) && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => RequestAnchor();

	[Rpc.Host]
	private void RequestAnchor()
	{
		var player = Owner;
		if ( !IsEquippedBy( player ) || player.Network.Owner != Rpc.Caller || !player.Controller.IsOnGround )
			return;

		var trace = LandingTrace( player );
		var feet = player.Controller.WorldPosition;
		var support = ProbeSupport( trace, feet );
		if ( !IsStableFloor( support ) || !TryValidateGround( player, trace, 32f, support, null, out _ ) )
			return;

		var anchor = GetAnchor( player );
		if ( anchor.IsValid() )
		{
			anchor.Place( support, RecallSettings.Lifetime );
			return;
		}

		var state = Scene.CreateObject();
		state.Name = "Recall anchor state";
		state.Flags |= GameObjectFlags.NotSaved;
		anchor = state.AddComponent<RecallAnchor>();
		anchor.PlayerObject = player.GameObject;
		anchor.Place( support, RecallSettings.Lifetime );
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

	protected override bool TryFindLanding( Player player, out Landing landing )
	{
		var trace = LandingTrace( player );
		return TryValidateGround( player, trace, MaxDistance, FindGround( player, trace, MaxDistance ), null, out landing );
	}

	private static SceneTraceResult ProbeSupport( SceneTrace trace, Vector3 point )
		=> trace.Ray( point + Vector3.Up * 4f, point + Vector3.Down * 12f ).Run();

	private static bool IsStableFloor( SceneTraceResult floor )
		=> floor.Hit && !floor.StartedSolid && floor.Normal.z >= 0.7071f
			&& ( !floor.GameObject.IsValid() || !floor.GameObject.GetComponentInParent<Rigidbody>( true ).IsValid() );

	protected override void OnTeleportAccepted( Vector3 departure, Vector3 destination )
	{
		GetAnchor( Owner )?.GameObject.Destroy();
		PlayTeleportSounds( departure, destination );
	}

	protected override void OnTeleported() => _timeSinceReturn = 0;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Application.IsDedicatedServer )
			return;

		var player = Owner;
		if ( !IsEquippedBy( player ) )
		{
			ClearBodyPose();
			_marker?.Hide();
			return;
		}

		var anchor = GetAnchor( player );
		var cooldown = GetCooldown( player );
		float placement = anchor.IsValid() ? Squeeze( anchor.Lifetime - anchor.Remaining ) : 0;
		float recall = cooldown.IsValid() ? Squeeze( cooldown.Elapsed ) : 0;
		float squeeze = MathF.Max( placement, recall );
		PoseBody( player, squeeze );
		ViewModel?.GetComponent<BlinkViewModel>()?.Pose( 0, squeeze );

		if ( player.IsLocalPlayer && anchor.IsValid() && !SpawnMenuHost.IsOpen )
		{
			_marker ??= new BlinkMarker( Scene, "Recall", Amber );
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
		if ( !body.IsValid() || !BlinkViewModel.TryFindPalmRotation( body.Model, out var palmToHand ) )
			return;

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

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( SpawnMenuHost.IsOpen || !IsEquippedBy( Owner ) )
			return;

		float fade = 1f - Math.Clamp( (float)_timeSinceReturn / 0.22f, 0, 1 );
		if ( fade > 0 )
			painter.Texture( Texture.White, painter.Bounds, Amber.WithAlpha( 0.33f * fade * fade ) );

		var anchor = GetAnchor( Owner );
		var cooldown = GetCooldown( Owner );
		string status = GetStatus( Owner, anchor, cooldown );
		TeleportHud.DrawLine( painter, 0, "Right-click · Place anchor" );
		TeleportHud.DrawLine( painter, 1, "Left-click · Recall" );
		TeleportHud.DrawLine( painter, 2, status );
	}

	private string GetStatus( Player player, RecallAnchor anchor, TeleportCooldown cooldown )
	{
		if ( !anchor.IsValid() )
			return cooldown?.Remaining > 0 ? $"No anchor · Cooling down {MathF.Ceiling( cooldown.Remaining )}s" : "No anchor";

		string expiry = $"Anchor expires in {MathF.Ceiling( anchor.Remaining )}s";
		if ( cooldown?.Remaining > 0 )
			return $"{expiry} · Cooling down {MathF.Ceiling( cooldown.Remaining )}s";
		if ( player.Controller.WorldPosition.Distance( anchor.Point ) > MaxDistance )
			return $"{expiry} · Out of range";
		return TryFindLanding( player, out _ ) ? expiry : $"{expiry} · Blocked";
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
