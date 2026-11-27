using Heightfield = OpenTPW.ModelFile.HeightfieldData;

namespace OpenTPW.Park;

/// <summary>A map cell the hoarding line runs through, with the piece it shows.</summary>
/// <param name="Piece">Index into <see cref="Hoardings.Models"/>.</param>
/// <param name="RotationDegrees">The cell rotation (MapCell_SelectTrackTile); the model is turned by 360 minus it.</param>
public readonly record struct HoardingCell( int X, int Z, int Piece, int RotationDegrees );

/// <summary>
/// The fence around the park. The save does not hold it: ParkMap_Init (US 0x52f050) rebuilds it every time the map is
/// set up, through Hoardings_Build (US 0x5323f0), which draws it with the path tool (Build_Click, US 0x524960) along the
/// level's <c>hoardings.sam</c> clicks. Each cell then gets its piece from its links (MapCell_SelectTrackTile, US 0x53a540,
/// type 0x19).
/// </summary>
public static class Hoardings
{
	/// <summary>
	/// The 28-entry piece table (US 0x763608, 12-byte entries: handle, name, flags) as Hoardings_LoadPieceModels
	/// (US 0x522e40) fills it: an entry without a name takes the previous entry's model.
	/// </summary>
	public static readonly IReadOnlyList<string> Models = Resolve(
	[
		"ho_fos1", "ho_end1", "ho_fos1", "ho_fob1", "ho_fos1", null, null, null, null, "ho_fos4", null, null, "ho_fos4", null,
		null, "ho_fos4", null, null, "ho_fos4", "ho_fob2", "ho_fos2", null, null, "ho_fos3", null, null, "ho_fob3", "ho_fob4"
	] );

	// Direction bits as the map uses them (offsets set up at US 0x4d9a50): clockwise from north, diagonals in between.
	private const int North = 0x01, East = 0x04, South = 0x10, West = 0x40;

	/// <summary>
	/// The link table MapCell_SelectTrackTile uses for type 0x19 (US 0x762ff0, 16 entries of tile, rotation, links): an exact
	/// match first, then the first entry whose links are all present. The tile's high word (4) is replaced by 5.
	/// </summary>
	private static readonly (int Tile, int Rotation, int Links)[] LinkTable =
	[
		(2, 0, 0x11), (2, 90, 0x44), (1, 0, 0x10), (1, 90, 0x40), (1, 180, 0x01), (1, 270, 0x04),
		(3, 0, 0x14), (3, 90, 0x50), (3, 180, 0x41), (3, 270, 0x05),
		(5, 0, 0x15), (6, 0, 0x45), (7, 0, 0x51), (8, 0, 0x54), (4, 0, 0x55), (0, 0, 0x00)
	];

	/// <summary><c>HoardingClicks[n].X/Y</c> up to the X of 512 that ends the list (Hoardings_Build, US 0x5323f0).</summary>
	/// <exception cref="InvalidDataException">A click has an X but no Y.</exception>
	public static IReadOnlyList<(int X, int Z)> Clicks( SettingsFile settings, string source )
	{
		var clicks = new List<(int X, int Z)>();
		for ( int i = 0; int.TryParse( settings[$"HoardingClicks[{i}].X"], out var x ) && x != 512; i++ )
		{
			if ( !int.TryParse( settings[$"HoardingClicks[{i}].Y"], out var z ) )
				throw new InvalidDataException( $"{source}: HoardingClicks[{i}] has no Y" );
			clicks.Add( (x, z) );
		}
		return clicks;
	}

	/// <summary>
	/// Hoardings_Build's line: from (entrance B x + 3, its y) through every click (relative to that start) up to the
	/// terminating X of 512. The clicks are axis-aligned and the path tool puts a hoarding cell on every second map cell
	/// between them, each linked to the next: a piece is 2 × 2 cells (Hoarding_PlacePiece). Retail's jungle line, read from
	/// memory with the park open, has exactly these 107 cells (2026-11-27).
	/// </summary>
	/// <param name="clicks"><c>HoardingClicks[n].X/Y</c> before the terminator.</param>
	/// <param name="entranceA"><c>FixedItemInfo.EntranceAPosX/Y</c> (Park_GetEntranceCell, US 0x4d8690, index 0).</param>
	/// <param name="entranceB"><c>FixedItemInfo.EntranceBPosX/Y</c> (index 1).</param>
	/// <param name="random">
	/// Stands in for the game's generator (FUN_00516330 (US 0x516330)), which picks the straight pieces' look; the retail
	/// sequence is not reproduced.
	/// </param>
	/// <exception cref="InvalidDataException">Two consecutive clicks are not on one row or column, or an odd number of cells apart.</exception>
	public static IReadOnlyList<HoardingCell> Lay( IReadOnlyList<(int X, int Z)> clicks, (int X, int Z) entranceA,
		(int X, int Z) entranceB, Random random )
	{
		// Hoardings_Build: the line starts beside entrance B and the gap before entrance A is left open.
		var start = (X: entranceB.X + 3, Z: entranceB.Z);
		var end = (X: entranceA.X - 4, Z: entranceA.Z);

		var order = new List<(int X, int Z)>();
		var links = new Dictionary<(int X, int Z), int>();
		// mDirection (cell +0x0d): the direction of the last stroke through the cell, so a corner keeps the outgoing one and
		// the first cell the first stroke's (matches every retail jungle cell).
		var direction = new Dictionary<(int X, int Z), int>();
		void Visit( (int X, int Z) cell )
		{
			if ( links.TryAdd( cell, 0 ) )
				order.Add( cell );
		}

		(int X, int Z)? previous = null;
		foreach ( var click in clicks )
		{
			var cell = (X: start.X + click.X, Z: start.Z + click.Z);
			Visit( cell );
			if ( previous is { } from )
			{
				if ( from.X != cell.X && from.Z != cell.Z )
					throw new InvalidDataException( $"Hoarding clicks ({from.X}, {from.Z}) and ({cell.X}, {cell.Z}) are not on one line" );
				if ( (cell.X - from.X + cell.Z - from.Z) % 2 != 0 )
					throw new InvalidDataException( $"Hoarding clicks ({from.X}, {from.Z}) and ({cell.X}, {cell.Z}) are an odd number of cells apart" );

				int dx = 2 * Math.Sign( cell.X - from.X ), dz = 2 * Math.Sign( cell.Z - from.Z );
				int bit = dx > 0 ? East : dx < 0 ? West : dz > 0 ? South : North;
				direction[from] = bit;
				for ( var at = from; at != cell; )
				{
					var next = (X: at.X + dx, Z: at.Z + dz);
					Visit( next );
					links[at] |= bit;
					links[next] |= Opposite( bit );
					direction[next] = bit;
					at = next;
				}
			}
			previous = cell;
		}

		var cells = new List<HoardingCell>( order.Count );
		// FUN_00516330's draw and the last straight variant (US 0x820aec, 0x820af0), both statics that start at 0.
		int roll = 0, lastVariant = 0;
		foreach ( var cell in order )
		{
			int link = links[cell];
			// The two cells at the entrance gap show as straights, not end posts.
			if ( cell == start || cell == end )
				link |= Opposite( link );
			direction.TryGetValue( cell, out int heading );

			int count = BitCount( link & (North | East | South | West) );
			bool straight = count == 2 && ((link & (North | South)) == (North | South) || (link & (East | West)) == (East | West));
			bool corner = count == 2 && !straight;
			int turn = straight && heading is South or West ? 180 : 0;

			int index = Array.FindIndex( LinkTable, x => x.Links == link );
			if ( index < 0 )
				index = Array.FindIndex( LinkTable, x => (link & x.Links) == x.Links );
			var entry = LinkTable[index];
			int piece = entry.Tile, rotation = entry.Rotation + turn;

			// The cell flags (+0x0e) add 9, 0xc, 0xf or 0x12, or pick 0x1a/0x1b. They are 0 on all but one retail jungle cell:
			// (59, 39), where a two-cell strip of type-7 cells passes under the line, has flag 1 and shows piece 11. What sets
			// it is not traced, so that cell keeps its plain straight here.
			if ( corner && TurnsLeft( heading, link ) )
				piece += 0x10;
			if ( straight )
			{
				int variant = roll < 18 ? 0 : roll < 24 ? 0x14 : 0x17;
				if ( variant != lastVariant )
					piece += variant;
				lastVariant = variant;
				roll = random.Next( 30 );
			}

			cells.Add( new HoardingCell( cell.X, cell.Z, piece, rotation % 360 ) );
		}
		return cells;
	}

	/// <summary>
	/// Hoarding_PlacePiece (US 0x522f20): angle 360 − rotation with a static 2 × 2 shape (US 0x8179f8; only its size is set,
	/// so kind 0x33a's all-cells bit makes every cell count). The cell is first moved like MeshInstance_FootprintCorner
	/// would move it (90: z+1; 180: x+1, z+1; 270: x+1), so the turned rectangle covers cells x..x+1, z..z+1 at every angle
	/// and the piece turns about the corner they share.
	/// </summary>
	public static PlacedInstance Place( Heightfield terrain, HoardingCell cell )
	{
		int angle = QueuePieces.Angle( cell.RotationDegrees );
		var (x, z) = angle switch
		{
			90 => (cell.X, cell.Z + 1),
			180 => (cell.X + 1, cell.Z + 1),
			270 => (cell.X + 1, cell.Z),
			_ => (cell.X, cell.Z),
		};
		return Placement.Place( terrain, x, z, angle, 2, 2, TwoByTwo, PlacementKind.QueuePiece );
	}

	private static readonly FootprintShape TwoByTwo = new( ["..", ".."], ShapeCharacters.ThemeParkWorld );

	/// <summary>
	/// The (direction, links) pairs for which MapCell_SelectTrackTile adds 0x10 to a corner, copied as the game lists them.
	/// With the last stroke's direction only the first row can occur, and each of those is a left turn of the line.
	/// </summary>
	private static bool TurnsLeft( int direction, int link ) => (direction, link) switch
	{
		(North, 0x41) or (South, 0x14) or (East, 0x05) or (West, 0x50) => true,
		(North, 0x50) or (East, 0x41) or (South, 0x05) or (West, 0x14) => true,
		_ => false,
	};

	/// <summary>Direction_Opposite (US 0x4d8c00): meant for one bit; below 0x10 shifted up by 4, otherwise down.</summary>
	private static int Opposite( int bits ) => bits == 0 ? 0 : bits < 0x10 ? bits << 4 : bits >> 4;

	private static int BitCount( int value ) => System.Numerics.BitOperations.PopCount( (uint)value );

	private static IReadOnlyList<string> Resolve( string?[] names )
	{
		var models = new string[names.Length];
		for ( int i = 0; i < names.Length; i++ )
			models[i] = names[i] ?? models[i - 1];
		return models;
	}
}
