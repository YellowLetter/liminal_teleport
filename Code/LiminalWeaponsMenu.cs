using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.UI;

namespace LiminalTeleport;

internal sealed class LiminalWeaponsMenu : GameObjectSystem<LiminalWeaponsMenu>
{
	private const string Label = "Liminal Teleport";
	private const string Category = "Weapon/Liminal Teleport";
	private const string BlinkIcon = "weapons/blink/blink-icon.png";
	private const string RecallIcon = "weapons/recall/recall-icon.png";

	public LiminalWeaponsMenu( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 0, UpdateMenu, "Liminal Teleport weapon category" );
	}

	private static void UpdateMenu()
	{
		if ( !SpawnMenuHost.IsOpen || SpawnMenuHost.GetActiveMode() is not SpawnMenu menu )
			return;

		foreach ( var tile in menu.Descendants.OfType<SpawnMenuIcon>() )
		{
			switch ( tile.Ident )
			{
				case "entity:weapons/blink/blink.sent":
					tile.Icon = BlinkIcon;
					break;
				case "entity:weapons/recall/recall.sent":
					tile.Icon = RecallIcon;
					break;
			}
		}

		var weapons = menu.Descendants.OfType<WeaponsPage>().FirstOrDefault();
		var tree = weapons?.Descendants.OfType<TreeView<BaseSpawnMenu.SpawnMenuOption>>().FirstOrDefault();
		if ( tree?.Roots is not IList<BaseSpawnMenu.SpawnMenuOption> roots
			|| roots.Any( option => option.Key == Label ) )
			return;

		var utility = roots.FirstOrDefault( option => option.Name == "#spawnmenu.weapon.utility" );
		roots.Insert( utility is null ? 0 : roots.IndexOf( utility ) + 1, new()
		{
			Name = Label,
			Icon = "near_me",
			Tokenize = false,
			PanelCreator = () => new EntityListLocal { Category = Category }
		} );
		tree.Refresh();
	}
}
