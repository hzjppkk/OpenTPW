using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenTPW.Park;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenTPW.Tests;

/// <summary>The Theme Park World side of the shared park library: the save adapter, object catalog and terrain tiles on retail data.</summary>
[TestClass]
public class ParkSaveTests
{
	private static IEnumerable<(string Level, SaveFile Save)> StartingParks()
	{
		GameData.Require();
		foreach ( var level in FileSystem.GetDirectories( "levels" ) )
			if ( FileSystem.GetFiles( level ).FirstOrDefault( x => Path.GetFileName( x ).Equals( "Easymode.TPWI", StringComparison.OrdinalIgnoreCase ) ) is { } path )
				yield return (Path.GetFileName( level ), new SaveFile( path ));
	}

	[TestMethod]
	public void TheAdapterExposesTheSavedObjectsAndTiles()
	{
		int checkedParks = 0;
		foreach ( var (level, file) in StartingParks() )
		{
			checkedParks++;
			IParkSave save = new ParkSave( file );
			Assert.AreEqual( file.Objects.Count(), save.Objects.Count, level );
			foreach ( var (saved, item) in save.Objects.Zip( file.Objects ) )
			{
				Assert.AreEqual( item.TypeId, saved.TypeId, level );
				Assert.AreEqual( item.Angle, saved.AngleDegrees, level );
				// mTopLeft is 1 + z * 128 + x of the origin cell, or 0 off the map.
				Assert.IsTrue( saved.TopLeft is >= 0 and <= 128 * 128, $"{level}: {saved.TopLeft}" );
			}

			var tiles = save.MapTiles.ToList();
			Assert.AreEqual( 128 * 128, tiles.Count, level );
			Assert.IsTrue( tiles.All( tile => tile.Set is 0 or 1 or 2 && tile.RotationDegrees % 90 == 0 ), level );
			// Queue pieces are the type 3 cells of tile set 2 and nothing else.
			var queue = save.QueueCells.ToList();
			Assert.AreEqual( tiles.Count( tile => tile.Set == 2 ), queue.Count, level );
			Assert.IsTrue( queue.All( cell => cell.Tile < QueuePieces.Models.Count ), level );
		}
		Assert.IsTrue( checkedParks > 0 );
	}

	[TestMethod]
	public void EveryStartingObjectIsOnTheCatalogAndPlacesInsideTheMap()
	{
		foreach ( var (level, file) in StartingParks() )
		{
			var catalog = new ParkObjectCatalog( level );
			var terrain = new ModelFile( $"levels/{level}/terrain/base.md2" ).Heightfield!;
			var origin = SavedPark.FixedItemOrigin( level );
			foreach ( var saved in new ParkSave( file ).Objects )
			{
				var type = catalog.Find( saved.TypeId );
				Assert.IsNotNull( type, $"{level}: type {saved.TypeId}" );
				var placed = ObjectPlacement.Place( terrain, type, saved, origin );
				if ( placed == null )
				{
					Assert.IsFalse( type.IsFixed, $"{level}: fixed type {saved.TypeId} is always placed" );
					Assert.AreEqual( 0, saved.TopLeft, $"{level}: type {saved.TypeId}" );
					continue;
				}
				if ( !type.IsFixed )
					Assert.IsTrue( placed.TopLeftX >= 0 && placed.TopLeftZ >= 0 && placed.TopLeftX + placed.ExtentX <= 128
						&& placed.TopLeftZ + placed.ExtentZ <= 128, $"{level}: type {saved.TypeId} at {saved.TopLeft}" );
			}
		}
	}

	/// <summary>
	/// Footprints of the objects placed in the jungle's starting park are cells the save map gave to an object (type 4), the
	/// check <c>shared\blocks\park-placement\evidence\shape_check.txt</c> made for saved games, here for the shipped start.
	/// </summary>
	[TestMethod]
	public void StartingObjectFootprintsLieOnObjectCellsOfTheSaveMap()
	{
		foreach ( var (level, file) in StartingParks() )
		{
			var catalog = new ParkObjectCatalog( level );
			var terrain = new ModelFile( $"levels/{level}/terrain/base.md2" ).Heightfield!;
			foreach ( var saved in new ParkSave( file ).Objects )
			{
				var type = catalog.Find( saved.TypeId )!;
				if ( type.IsFixed || type.Info.Shape is not { } shape || ObjectPlacement.Place( terrain, type, saved, (0, 0) ) is not { } placed )
					continue;
				foreach ( var (x, z) in Placement.OccupiedCells( placed, shape ) )
					Assert.AreEqual( 4, file.Map[z * SaveFile.MapSize + x].Type, $"{level}: type {saved.TypeId} cell {x},{z}" );
			}
		}
	}

	[TestMethod]
	public void EverySampleSaveAcrossAllThemesPlacesCleanly()
	{
		GameData.Require();
		string? samplesDir = FindSampleSavesDirectory();
		Assert.IsNotNull( samplesDir, "work/samples/saves directory is required for multi-theme verification." );

		(string Level, string File)[] samples =
		[
			("fantasy", "b0317_fantasy_save_allresearched.TPWS"),
			("hallow", "b0317_hallow_save_allresearched.TPWS"),
			("jungle", "b0317_jungle_save_allresearched.TPWS"),
			("space", "b0317_space_save_allresearched.TPWS"),
		];

		foreach ( var (level, fileName) in samples )
		{
			string path = Path.Combine( samplesDir, fileName );
			using var stream = File.OpenRead( path );
			var saveFile = new SaveFile( stream );
			IParkSave save = new ParkSave( saveFile );
			var catalog = new ParkObjectCatalog( level );
			var terrain = new ModelFile( $"levels/{level}/terrain/base.md2" ).Heightfield!;
			var origin = SavedPark.FixedItemOrigin( level );

			foreach ( var saved in save.Objects )
			{
				var type = catalog.Find( saved.TypeId );
				Assert.IsNotNull( type, $"{fileName}: unknown type {saved.TypeId}" );
				var placed = ObjectPlacement.Place( terrain, type, saved, origin );
				if ( placed != null && !type.IsFixed )
					Assert.IsTrue( placed.TopLeftX >= 0 && placed.TopLeftZ >= 0 && placed.TopLeftX + placed.ExtentX <= 128
						&& placed.TopLeftZ + placed.ExtentZ <= 128, $"{fileName}: type {saved.TypeId} out of bounds" );
			}

			foreach ( var cell in save.QueueCells )
				Assert.IsTrue( cell.Tile < QueuePieces.Models.Count, $"{fileName}: queue tile {cell.Tile} out of range" );
		}
	}

	private static string? FindSampleSavesDirectory()
	{
		for ( var dir = new DirectoryInfo( AppContext.BaseDirectory ); dir != null; dir = dir.Parent )
		{
			string direct = Path.Combine( dir.FullName, "work", "samples", "saves" );
			if ( Directory.Exists( direct ) ) return direct;
			string nested = Path.Combine( dir.FullName, "OpenTPW", "work", "samples", "saves" );
			if ( Directory.Exists( nested ) ) return nested;
		}
		return null;
	}

	[TestMethod]
	public void TheStartingParkTilesWriteIntoTheTerrainCells()
	{
		foreach ( var (level, file) in StartingParks() )
		{
			var model = new ModelFile( $"levels/{level}/terrain/base.md2" );
			var terrain = model.Heightfield!;
			var tctPath = FileSystem.GetFiles( $"levels/{level}/terrain" ).Single( x => x.EndsWith( ".tct", StringComparison.OrdinalIgnoreCase ) );
			var tct = new TctFile( FileSystem.OpenRead( tctPath ) );
			var cells = new TerrainCells( terrain, model.TextureNames, new TileTables( tct, "PathTex", "QueueTex" ) );
			var before = new bool[terrain.Width * terrain.Depth];
			for ( int z = 0; z < terrain.Depth; z++ )
				for ( int x = 0; x < terrain.Width; x++ )
					before[z * terrain.Width + x] = cells.IsDrawn( x, z );

			IParkSave save = new ParkSave( file );
			cells.Apply( save.MapTiles );

			var pathStems = tct["PathTex"].Where( stem => stem.Length > 0 ).ToHashSet( StringComparer.OrdinalIgnoreCase );
			int paths = 0;
			foreach ( var tile in save.MapTiles.Where( tile => tile.X < terrain.Width && tile.Z < terrain.Depth ) )
			{
				bool path = tile.Set == 1;
				if ( path )
				{
					paths++;
					Assert.IsTrue( cells.IsDrawn( tile.X, tile.Z ), $"{level}: path {tile.X},{tile.Z}" );
					Assert.IsTrue( pathStems.Contains( cells.TextureAt( tile.X, tile.Z ) ), $"{level}: path {tile.X},{tile.Z} is {cells.TextureAt( tile.X, tile.Z )}" );
				}
				else if ( tile.Set == 2 || tile is { Set: 0, Tile: TerrainCells.HideTile } )
				{
					Assert.IsFalse( cells.IsDrawn( tile.X, tile.Z ), $"{level}: hidden {tile.X},{tile.Z}" );
				}
				else if ( tile is { Set: 0, Tile: TerrainCells.RestoreTile } )
				{
					Assert.AreEqual( before[tile.Z * terrain.Width + tile.X], cells.IsDrawn( tile.X, tile.Z ), $"{level}: restored {tile.X},{tile.Z}" );
				}
			}
			Assert.IsTrue( paths > 0, level );
		}
	}
}
