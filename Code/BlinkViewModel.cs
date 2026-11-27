using System;
using Sandbox;

namespace LiminalTeleport;

public sealed class BlinkViewModel : global::ViewModel
{
	private ArmRig _rig;

	internal void Pose( float flip, float? squeeze = null )
	{
		if ( Renderer is not SkinnedModelRenderer renderer || !renderer.SceneModel.IsValid() )
			return;

		if ( _rig?.Model != renderer.Model )
			_rig = ArmRig.Create( renderer.Model );

		_rig?.Pose( renderer.SceneModel, flip, squeeze );
	}

	internal static bool TryFindPalmRotation( Model model, out Rotation palmToHand )
	{
		palmToHand = Rotation.Identity;
		var hand = model?.Bones.GetBone( "hand_R" );
		var middle = model?.Bones.GetBone( "finger_middle_0_R" );
		var index = model?.Bones.GetBone( "finger_index_0_R" );
		var pinky = model?.Bones.GetBone( "finger_pinky_0_R" );
		if ( hand is null || middle is null || index is null || pinky is null )
			return false;

		var handBind = hand.LocalTransform;
		var forward = (middle.LocalTransform.Position - handBind.Position).Normal;
		var thumbSide = (index.LocalTransform.Position - pinky.LocalTransform.Position).Normal;
		var palm = thumbSide.Cross( forward ).Normal;
		palmToHand = Rotation.LookAt( forward, palm ).Inverse * handBind.Rotation;
		return true;
	}

	private sealed class ArmRig
	{
		internal readonly Model Model;
		private readonly BoneCollection.Bone _upper;
		private readonly BoneCollection.Bone _lower;
		private readonly BoneCollection.Bone _hand;
		private readonly BoneCollection.Bone _unusedArm;
		private readonly Transform _upperBind;
		private readonly Transform _lowerBind;
		private readonly Transform _handBind;
		private readonly Rotation _palmToHand;

		private ArmRig( Model model, BoneCollection.Bone upper, BoneCollection.Bone lower, BoneCollection.Bone hand,
			BoneCollection.Bone unusedArm, Rotation palmToHand )
		{
			Model = model;
			_upper = upper;
			_lower = lower;
			_hand = hand;
			_unusedArm = unusedArm;
			_upperBind = upper.LocalTransform;
			_lowerBind = lower.LocalTransform;
			_handBind = hand.LocalTransform;
			_palmToHand = palmToHand;
		}

		internal static ArmRig Create( Model model )
		{
			var upper = model?.Bones.GetBone( "arm_upper_R" );
			var lower = model?.Bones.GetBone( "arm_lower_R" );
			var hand = model?.Bones.GetBone( "hand_R" );
			var unusedArm = model?.Bones.GetBone( "clavicle_L" );
			if ( upper is null || lower is null || hand is null || unusedArm is null || !TryFindPalmRotation( model, out var palmToHand ) )
				return null;

			return new ArmRig( model, upper, lower, hand, unusedArm, palmToHand );
		}

		internal void Pose( SceneModel sceneModel, float flip, float? squeeze )
		{
			float curl = squeeze ?? 0;
			var shoulder = squeeze.HasValue ? new Vector3( -1f, -13f, -16f ) : new Vector3( -1f, -12f, -14f );
			var offset = squeeze.HasValue ? new Vector3( 22f - 2.2f * curl, -1f, 7f - curl ) : new Vector3( 21f, 4f, 7f - 2f * flip );
			float upperLength = (_lowerBind.Position - _upperBind.Position).Length;
			float lowerLength = (_handBind.Position - _lowerBind.Position).Length;
			float reach = Math.Clamp( offset.Length, MathF.Abs( upperLength - lowerLength ) + 0.01f, upperLength + lowerLength - 0.01f );
			var direction = offset.Normal;
			var bend = squeeze.HasValue ? Vector3.Down : new Vector3( 0, -1, -2 );
			bend = (bend - direction * bend.Dot( direction )).Normal;

			// Solve the two arm segments in viewmodel space while preserving their bind lengths.
			float along = (upperLength * upperLength - lowerLength * lowerLength + reach * reach) / (2 * reach);
			float away = MathF.Sqrt( MathF.Max( 0, upperLength * upperLength - along * along ) );
			var elbow = shoulder + direction * along + bend * away;
			var wrist = shoulder + direction * reach;
			var forward = (wrist - elbow).Normal;
			var palm = squeeze.HasValue ? Rotation.FromAxis( forward, -42f - 16f * curl ) * Vector3.Up
				: Rotation.FromAxis( forward, -180 * flip ) * Vector3.Up;
			palm = (palm - forward * palm.Dot( forward )).Normal;

			var upper = PointBone( _upperBind, _lowerBind.Position, shoulder, elbow );
			var lower = PointBone( _lowerBind, _handBind.Position, elbow, wrist );
			var hand = new Transform( wrist, Rotation.LookAt( forward, palm ) * _palmToHand );

			PoseChildren( sceneModel, _upper, upper, lower, hand, forward, palm, curl );
			// The stock mesh includes both arms. Keep the unused arm outside the first-person view.
			PoseChildren( sceneModel, _unusedArm, _unusedArm.LocalTransform.WithPosition( new Vector3( -64, 24, -64 ) ), lower, hand, forward, palm, 0 );
		}

		private static Transform PointBone( Transform bind, Vector3 bindTip, Vector3 start, Vector3 end )
		{
			var rotation = Rotation.FromToRotation( (bindTip - bind.Position).Normal, (end - start).Normal );
			return new Transform( start, rotation * bind.Rotation );
		}

		private void PoseChildren( SceneModel sceneModel, BoneCollection.Bone bone, Transform pose,
			Transform lower, Transform hand, Vector3 forward, Vector3 palm, float curl )
		{
			if ( bone == _lower )
				pose = lower;
			else if ( bone == _hand )
				pose = hand;
			else if ( curl > 0 && (bone.Name is "finger_thumb_0_R" or "finger_thumb_1_R") )
			{
				foreach ( var tip in bone.Children )
				{
					var segment = bone.LocalTransform.ToLocal( tip.LocalTransform ).Position;
					var current = (pose.Rotation * segment).Normal;
					var outward = forward.Cross( palm ).Normal;
					// Keep the thumb on the index side, alongside the closed fingers.
					var closed = bone.Name == "finger_thumb_0_R"
						? (forward * 0.9f + outward * 0.22f + palm * 0.15f).Normal
						: (forward * 0.62f + outward * 0.12f + palm * 0.52f).Normal;
					var target = Vector3.Lerp( current, closed, curl ).Normal;
					pose = pose.WithRotation( Rotation.FromToRotation( current, target ) * pose.Rotation );
					break;
				}
			}
			else if ( bone.Name.StartsWith( "finger_", StringComparison.Ordinal )
				&& !bone.Name.StartsWith( "finger_thumb", StringComparison.Ordinal )
				&& (bone.Name.EndsWith( "_0_R", StringComparison.Ordinal ) || bone.Name.EndsWith( "_1_R", StringComparison.Ordinal )) )
			{
				foreach ( var tip in bone.Children )
				{
					var segment = bone.LocalTransform.ToLocal( tip.LocalTransform ).Position;
					var current = (pose.Rotation * segment).Normal;
					var across = forward.Cross( palm ).Normal;
					bool middleJoint = bone.Name.EndsWith( "_1_R", StringComparison.Ordinal );
					float bend = (7f + curl * (middleJoint ? 125f : 61f )) * MathF.PI / 180f;
					var target = (forward * MathF.Cos( bend ) + palm * MathF.Sin( bend )
						+ across * current.Dot( across ) * (1f - 0.85f * curl)).Normal;
					pose = pose.WithRotation( Rotation.FromToRotation( current, target ) * pose.Rotation );
					break;
				}
			}
			else if ( curl > 0 && bone.Name.StartsWith( "finger_", StringComparison.Ordinal )
				&& !bone.Name.StartsWith( "finger_thumb", StringComparison.Ordinal )
				&& bone.Name.EndsWith( "_2_R", StringComparison.Ordinal ) )
			{
				var hinge = forward.Cross( palm ).Normal;
				pose = pose.WithRotation( Rotation.FromAxis( hinge, 36f * curl ) * pose.Rotation );
			}

			sceneModel.SetBoneOverride( bone.Index, pose );
			foreach ( var child in bone.Children )
			{
				// BoneCollection's bind transforms are relative to the model, as are the overrides.
				var relative = bone.LocalTransform.ToLocal( child.LocalTransform );
				PoseChildren( sceneModel, child, pose.ToWorld( relative ), lower, hand, forward, palm, curl );
			}
		}
	}
}
