using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTPW.Park;
using System;
using System.Linq;
using Heightfield = OpenTPW.ModelFile.HeightfieldData;

namespace OpenTPW.Tests;

[TestClass]
public class ParkHoardingTests
{
	[TestMethod]
	public void ALineAroundASquareHasCornersStraightsAndAnOpenGap()
	{
		// Entrances at (10, 10) and (11, 10): the line starts at (14, 10) and must end at (6, 10), a cell every second cell.
		var clicks = new (int, int)[] { (0, 0), (0, 4), (-8, 4), (-8, 0) };
		var cells = Hoardings.Lay( clicks, (10, 10), (11, 10), new Random( 0 ) );

		Assert.AreEqual( 3 + 4 + 2, cells.Count );
		Assert.IsTrue( cells.All( x => x.X % 2 == 0 && x.Z % 2 == 0 ) );
		Assert.AreEqual( cells.Count, cells.Select( x => (x.X, x.Z) ).Distinct().Count() );
		// Both gap cells are straights along the line, not end posts.
		foreach ( var end in new[] { cells[0], cells[^1] } )
			Assert.AreNotEqual( "ho_end1", Hoardings.Models[end.Piece] );
		// Down the east side then west along the south side: the turn at (14, 14) is a right turn, at (6, 14) a right turn too.
		var corner = cells.Single( x => (x.X, x.Z) == (14, 14) );
		Assert.AreEqual( "ho_fob1", Hoardings.Models[corner.Piece] );
		Assert.AreEqual( 180, corner.RotationDegrees );
	}

	[TestMethod]
	public void ALeftTurnTakesTheSecondCorner()
	{
		// East, then north: a left turn at (6, 0) + start.
		var cells = Hoardings.Lay( new (int, int)[] { (0, 0), (6, 0), (6, -4) }, (0, 50), (0, 0), new Random( 0 ) );
		var corner = cells.Single( x => (x.X, x.Z) == (9, 0) );
		Assert.AreEqual( "ho_fob2", Hoardings.Models[corner.Piece] );
	}

	[TestMethod]
	[DataRow( 0 )]
	[DataRow( 90 )]
	[DataRow( 180 )]
	[DataRow( 270 )]
	public void APieceCoversTheSameTwoByTwoCellsAtEveryAngle( int rotation )
	{
		var terrain = new Heightfield { Width = 20, Depth = 20, CellSizeX = 10, CellSizeZ = 10, Heights = new float[21 * 21], Cells = new uint[400] };
		var placed = Hoardings.Place( terrain, new HoardingCell( 5, 7, 2, rotation ) );
		Assert.AreEqual( (5, 7, 2, 2), (placed.TopLeftX, placed.TopLeftZ, placed.ExtentX, placed.ExtentZ) );
	}

	[TestMethod]
	[DataRow( "jungle", 107 )]
	[DataRow( "fantasy", 107 )]
	[DataRow( "hallow", 107 )]
	[DataRow( "space", 105 )]
	public void EveryLevelsHoardingsLayOut( string level, int count )
	{
		GameData.Require();
		var path = $"levels/{level}/Hoardings.sam";
		var clicks = Hoardings.Clicks( new SettingsFile( path ), path );
		var settings = new SettingsFile( $"levels/{level}/Standard.sam" );
		(int, int) Entrance( string name ) =>
			(int.Parse( settings[$"FixedItemInfo.Entrance{name}PosX"] ), int.Parse( settings[$"FixedItemInfo.Entrance{name}PosY"] ));

		var cells = Hoardings.Lay( clicks, Entrance( "A" ), Entrance( "B" ), new Random( 0 ) );
		Assert.AreEqual( count, cells.Count );
		Assert.IsTrue( cells.All( x => x.Piece >= 0 && x.Piece < Hoardings.Models.Count ) );
		// The wads mix .md2 and .MD2.
		var files = FileSystem.GetFiles( $"levels/{level}/hoarding" ).Select( System.IO.Path.GetFileName ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in cells.Select( x => Hoardings.Models[x.Piece] ).Distinct() )
			Assert.IsTrue( files.Contains( name + ".md2" ), name );
	}
}
