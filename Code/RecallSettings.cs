using System;
using Sandbox;

namespace LiminalTeleport;

public static class RecallSettings
{
	private const ConVarFlags ServerSetting = ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Admin;

	[Title( "Anchor lifetime" ), Group( "Liminal Teleport" ), ServerSettings.Section( "Recall" )]
	[Range( 5, 120 ), Step( 1 )]
	[ConVar( "liminalteleport.recall.lifetime", ServerSetting, Help = "How long a new Recall anchor lasts, in seconds." )]
	public static int Lifetime { get; set => field = Math.Clamp( value, 5, 120 ); } = 30;

	[Title( "Recall cooldown" ), Group( "Liminal Teleport" ), ServerSettings.Section( "Recall" )]
	[Range( 0.25f, 30f ), Step( 0.25f )]
	[ConVar( "liminalteleport.recall.cooldown", ServerSetting, Help = "Seconds before a player can Recall again." )]
	public static float Cooldown { get; set { if ( float.IsFinite( value ) ) field = Math.Clamp( value, 0.25f, 30f ); } } = 5f;

	[Title( "Maximum recall distance" ), Group( "Liminal Teleport" ), ServerSettings.Section( "Recall" )]
	[Range( 64, 8192 ), Step( 1 )]
	[ConVar( "liminalteleport.recall.distance", ServerSetting, Help = "The maximum Recall distance in world units." )]
	public static int Distance { get; set => field = Math.Clamp( value, 64, 8192 ); } = 2048;
}
