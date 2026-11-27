using System;
using Sandbox;

namespace LiminalTeleport;

public static class BlinkSettings
{
	private const ConVarFlags ServerSetting = ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Admin;

	private static int _distance = 600;
	private static float _cooldown = 2f;

	[Title( "Maximum teleport distance" ), Group( "Liminal Teleport" ), ServerSettings.Section( "Blink" )]
	[Range( 64, 2048 ), Step( 1 )]
	[ConVar( "liminalteleport.blink.distance", ServerSetting, Help = "The maximum Blink distance in world units." )]
	public static int Distance
	{
		get => _distance;
		set => _distance = Math.Clamp( value, 64, 2048 );
	}

	[Title( "Teleport cooldown" ), Group( "Liminal Teleport" ), ServerSettings.Section( "Blink" )]
	[Range( 0.25f, 15f ), Step( 0.25f )]
	[ConVar( "liminalteleport.blink.cooldown", ServerSetting, Help = "Seconds before a player can Blink again." )]
	public static float Cooldown
	{
		get => _cooldown;
		set
		{
			if ( float.IsFinite( value ) )
				_cooldown = Math.Clamp( value, 0.25f, 15f );
		}
	}
}
