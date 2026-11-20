using OpenTPW.Park;

namespace OpenTPW;

/// <summary>
/// A Theme Park World save as the shared park library reads it (<see cref="IParkSave"/>). It wraps <see cref="SaveFile"/> instead
/// of making that class implement the interface because <c>OpenTPW.Park</c> already depends on <c>OpenTPW.Files</c>.
/// </summary>
public sealed class ParkSave( SaveFile save ) : IParkSave
{
	public SaveFile Save { get; } = save;

	/// <summary>Every object thing, including those parked off the map (mTopLeft 0).</summary>
	public IReadOnlyList<SavedObject> Objects { get; } =
		save.Objects.Select( item => new SavedObject( item.TypeId, item.TopLeftId, item.Angle ) ).ToArray();

	/// <summary>Cells of type 3 with tile set 2 (MapCell_ApplyTile, US 0x5366e0: tile set 2 places a queue piece).</summary>
	public IEnumerable<QueueCell> QueueCells
	{
		get
		{
			for ( int i = 0; i < Save.Map.Length; i++ )
				if ( Save.Map[i] is { Type: 3, TileSet: 2 } cell )
					yield return new QueueCell( i % SaveFile.MapSize, i / SaveFile.MapSize, cell.Tile, cell.TileRotation );
		}
	}

	/// <summary>Every map cell's tile in map order, the order the post-load pass (US 0x4d83a0) applies them in.</summary>
	public IEnumerable<MapTile> MapTiles =>
		Save.Map.Select( ( cell, i ) => new MapTile( i % SaveFile.MapSize, i / SaveFile.MapSize, cell.TileSet, cell.Tile, cell.TileRotation ) );
}
