using System;
using System.Collections.Generic;
using Sandbox;
using Sandbox.UI;

public sealed class LiminalTeleportUi : GameObjectSystem, Component.ISceneStage
{
	private const string Category = "Weapon/Liminal Teleport";
	private LiminalTeleportServerSettings _settings;
	private bool _settingsCreationFailed;
	private ScreenPanel _hudScreen;
	private Panel _hud;
	private Panel _flash;
	private Label _hint;
	private Label _status;

	public LiminalTeleportUi( Scene scene ) : base( scene )
	{
	}

	public void End()
	{
		if ( !Game.IsPlaying )
			return;

		if ( Networking.IsHost && !_settings.IsValid() && !_settingsCreationFailed )
		{
			_settings = LiminalSettings.Find( Scene );
			if ( !_settings.IsValid() )
			{
				var state = Scene.CreateObject();
				state.Name = "Liminal Teleport server settings";
				state.Flags |= GameObjectFlags.NotSaved;
				try
				{
					_settings = state.AddComponent<LiminalTeleportServerSettings>();
					state.NetworkSpawn( new NetworkSpawnOptions { AlwaysTransmit = true } );
				}
				catch ( Exception error )
				{
					_settingsCreationFailed = true;
					state.Destroy();
					Log.Warning( $"Could not start Liminal Teleport server settings: {error.Message}" );
				}
			}
		}

		if ( Networking.IsHost && Networking.IsDedicatedServer )
			return;

		UpdateWeaponHud();
		UpdateSpawnMenu();
	}

	private void UpdateWeaponHud()
	{
		var player = Player.FindLocalPlayer();
		var weapon = player?.GetComponent<PlayerInventory>()?.ActiveWeapon as LiminalTeleportWeapon;
		if ( !weapon.IsValid() || !weapon.ShowWeaponHud( player ) || SpawnMenuHost.IsOpen )
		{
			if ( _hud is not null )
				_hud.Style.Set( "display", "none" );
			return;
		}

		if ( _hud is null )
			CreateHud();
		if ( _hud is null )
			return;

		_hud.Style.Set( "display", "flex" );
		_hint.Text = weapon.HudHint();
		_status.Text = weapon.HudStatus();
		_status.Style.Set( "display", string.IsNullOrEmpty( _status.Text ) ? "none" : "flex" );
		_flash.Style.BackgroundColor = weapon.HudFlashColor().WithAlpha( weapon.HudFlash() );
	}

	private void CreateHud()
	{
		if ( !_hudScreen.IsValid() )
		{
			var obj = Scene.CreateObject();
			obj.Name = "Liminal Teleport HUD";
			obj.NetworkMode = NetworkMode.Never;
			obj.Flags |= GameObjectFlags.NotSaved;
			_hudScreen = obj.AddComponent<ScreenPanel>();
		}
		var root = _hudScreen.GetPanel();
		if ( root is null )
			return;

		_hud = root.AddChild<Panel>();
		_hud.Style.Set( "position", "absolute" );
		_hud.Style.Set( "top", "0px" );
		_hud.Style.Set( "left", "0px" );
		_hud.Style.Set( "width", "100%" );
		_hud.Style.Set( "height", "100%" );
		_hud.Style.Set( "pointer-events", "none" );

		_flash = _hud.AddChild<Panel>();
		_flash.Style.Set( "position", "absolute" );
		_flash.Style.Set( "top", "0px" );
		_flash.Style.Set( "left", "0px" );
		_flash.Style.Set( "width", "100%" );
		_flash.Style.Set( "height", "100%" );

		var instructions = _hud.AddChild<Panel>();
		instructions.Style.Set( "position", "absolute" );
		instructions.Style.Set( "top", "24px" );
		instructions.Style.Set( "left", "12px" );
		instructions.Style.Set( "flex-direction", "column" );
		instructions.Style.Set( "padding", "6px 12px" );
		instructions.Style.Set( "background-color", "rgba(18, 21, 28, 0.72)" );
		instructions.Style.Set( "color", "white" );
		instructions.Style.Set( "font-size", "16px" );

		_hint = instructions.AddChild<Label>();
		_hint.Style.Set( "white-space", "pre" );
		_status = instructions.AddChild<Label>();
		_status.Style.Set( "margin-top", "4px" );
	}

	private void UpdateSpawnMenu()
	{
		if ( !SpawnMenuHost.IsOpen || SpawnMenuHost.GetActiveMode() is not SpawnMenu menu )
			return;

		WeaponsPage weapons = null;
		foreach ( var panel in menu.Descendants )
		{
			if ( panel is SpawnMenuIcon tile )
			{
				if ( tile.Ident == "entity:entity/blink.sent" )
					tile.Icon = "weapons/blink/blink-icon.vtex";
				else if ( tile.Ident == "entity:entity/recall.sent" )
					tile.Icon = "weapons/recall/recall-icon.vtex";
			}
			else if ( panel is WeaponsPage page )
			{
				weapons = page;
			}
		}

		if ( weapons is null )
			return;

		foreach ( var panel in weapons.Descendants )
		{
			if ( panel is TreeView<BaseSpawnMenu.SpawnMenuOption> tree )
			{
				UpdateWeaponCategory( tree );
				return;
			}
		}
	}

	private void UpdateWeaponCategory( TreeView<BaseSpawnMenu.SpawnMenuOption> tree )
	{
		if ( tree.Roots is not IList<BaseSpawnMenu.SpawnMenuOption> roots )
			return;

		BaseSpawnMenu.SpawnMenuOption category = null;
		int index = 0;
		foreach ( var option in roots )
		{
			if ( option.Key == "Liminal Teleport" )
				category = option;
			else if ( option.Name == "#spawnmenu.weapon.utility" )
				index = roots.IndexOf( option ) + 1;
		}

		bool changed = false;
		if ( category is null )
		{
			Func<ScriptedEntity, bool> show = entry => ShowWeaponEntry( entry );
			Func<Panel> create = () => new EntityListLocal { Category = Category, Where = show };
			category = new BaseSpawnMenu.SpawnMenuOption
			{
				Name = "Liminal Teleport",
				Icon = "near_me",
				Tokenize = false,
				PanelCreator = create
			};
			roots.Insert( index, category );
			changed = true;
		}

		if ( changed )
			tree.Refresh();
	}

	private static bool ShowWeaponEntry( ScriptedEntity entry )
	{
		// An older Workshop download can be mounted alongside the project.
		return entry.ResourcePath != "weapons/blink/blink.sent"
			&& entry.ResourcePath != "weapons/recall/recall.sent";
	}

}

[Icon( "near_me" )]
[Title( "Liminal Teleport" )]
[Group( "#spawnmenu.utility.group.utilities" )]
[Order( 4 )]
public sealed class LiminalTeleportSettingsPage : UtilityPage
{
	public override bool IsPageVisible() => Permissions.Has( Connection.Local, Permissions.Admin );

	public LiminalTeleportSettingsPage()
	{
		Panel panel = this;
		panel.Style.Set( "flex-direction", "column" );
		panel.Style.Set( "padding", "20px" );
		panel.Style.Set( "gap", "10px" );
		panel.Style.Set( "overflow", "scroll" );
		panel.Style.Set( "max-width", "540px" );

		var blinkDistance = AddSlider( panel, "Blink distance (units)", 64f, 2048f, 1f, LiminalSettings.BlinkRange() );
		var blinkCooldown = AddSlider( panel, "Blink cooldown (s)", 0.25f, 15f, 0.25f, LiminalSettings.BlinkDelay() );
		var recallDistance = AddSlider( panel, "Recall distance (units)", 64f, 8192f, 1f, LiminalSettings.RecallRange() );
		var recallCooldown = AddSlider( panel, "Recall cooldown (s)", 0.25f, 30f, 0.25f, LiminalSettings.RecallDelay() );
		var anchorLifetime = AddSlider( panel, "Anchor lifetime (s)", 5f, 120f, 1f, LiminalSettings.RecallLifetime() );
		Action onApply = () => LiminalSettings.Save( blinkDistance.Value, blinkCooldown.Value, recallDistance.Value, recallCooldown.Value, anchorLifetime.Value );
		var button = new Sandbox.UI.Button( "Apply server settings", onApply );
		button.Parent = panel;
	}

	private SliderControl AddSlider( Panel panel, string title, float min, float max, float step, float value )
	{
		var label = panel.AddChild<Label>();
		label.Text = title;
		var slider = panel.AddChild<SliderControl>();
		slider.Min = min;
		slider.Max = max;
		slider.Step = step;
		slider.Value = value;
		slider.ShowTextEntry = true;
		return slider;
	}
}
