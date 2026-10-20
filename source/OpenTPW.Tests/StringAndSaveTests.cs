using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenTPW.Tests;

[TestClass]
public class StringAndSaveTests
{
	[TestMethod]
	public void EveryStringTableReads()
	{
		GameData.Require();

		var tables = FileSystem.GetFiles( $"Language/{GameLanguage.Name}" ).Where( x => x.EndsWith( ".str", StringComparison.OrdinalIgnoreCase ) ).ToList();
		Assert.IsTrue( tables.Count > 0 );

		var failures = new List<string>();
		foreach ( var path in tables )
		{
			try
			{
				var bytes = File.ReadAllBytes( path );
				var file = new StringFile( new MemoryStream( bytes ) );
				if ( file.Entries.Length != BitConverter.ToInt32( bytes, 8 ) )
					failures.Add( $"{path}: {file.Entries.Length} entries" );
			}
			catch ( Exception e )
			{
				failures.Add( $"{path}: {e.Message}" );
			}
		}

		Assert.AreEqual( 0, failures.Count, string.Join( "\n", failures ) );
	}

	[TestMethod]
	public void EveryEntryReadsAsBlocksAndTemplatesKeepTheirArguments()
	{
		GameData.Require();

		int templates = 0;
		foreach ( var path in FileSystem.GetFiles( $"Language/{GameLanguage.Name}" ).Where( x => x.EndsWith( ".str", StringComparison.OrdinalIgnoreCase ) ) )
		{
			var file = new StringFile( new MemoryStream( File.ReadAllBytes( path ) ) );
			Assert.AreEqual( file.Entries.Length, file.Parts.Length, path );
			for ( int i = 0; i < file.Parts.Length; i++ )
			{
				var parts = file.Parts[i];
				Assert.AreEqual( parts.Length > 0 && parts[0].Text != null ? parts[0].Text : "", file.Entries[i], $"{path} #{i}" );
				if ( !parts.Any( p => p.Text == null ) ) continue;
				templates++;
				var args = Enumerable.Range( 0, parts.Where( p => p.Text == null ).Max( p => p.Argument ) + 1 ).Select( n => $"<{n}>" ).ToArray();
				var text = file.Format( i, args );
				foreach ( var slot in parts.Where( p => p.Text == null ) )
					StringAssert.Contains( text, $"<{slot.Argument}>", $"{path} #{i}" );
			}
		}
		Assert.IsTrue( templates > 0, "no argument templates found" );
	}

	[TestMethod]
	public void EveryFontReads()
	{
		GameData.Require();

		var fonts = FileSystem.GetFiles( $"Language/{GameLanguage.Name}" ).Where( x => x.EndsWith( ".bf4", StringComparison.OrdinalIgnoreCase ) ).ToList();

		// The lobby labels use TITLEMED.bf4
		Assert.IsTrue( fonts.Any( x => Path.GetFileName( x ).Equals( "TITLEMED.bf4", StringComparison.OrdinalIgnoreCase ) ) );

		var failures = new List<string>();
		foreach ( var path in fonts )
		{
			try
			{
				var font = new FontFile( new MemoryStream( File.ReadAllBytes( path ) ) );
				if ( font.Glyphs.Length == 0 || font.LineHeight - font.Top <= 0 )
					failures.Add( $"{path}: {font.Glyphs.Length} glyphs, height {font.LineHeight - font.Top}" );
			}
			catch ( Exception e )
			{
				failures.Add( $"{path}: {e.Message}" );
			}
		}

		Assert.AreEqual( 0, failures.Count, string.Join( "\n", failures ) );
	}

	[TestMethod]
	public void EverySaveInTheDataDecompresses()
	{
		GameData.Require();

		var saves = GameData.FindFiles( ".tpws" ).Concat( GameData.FindFiles( ".tpwi" ) ).ToList();
		if ( saves.Count == 0 )
			Assert.Inconclusive( "No saves in the game data" );

		foreach ( var path in saves )
			Assert.IsTrue( new SaveReader( FileSystem.OpenRead( path ) ).ReadFile().Length > 0, path );
	}

	[TestMethod]
	public void EverySaveParksObjectsKnownToTheLevels()
	{
		GameData.Require();

		var saves = GameData.FindFiles( ".tpws" ).Concat( GameData.FindFiles( ".tpwi" ) ).ToList();
		if ( saves.Count == 0 )
			Assert.Inconclusive( "No saves in the game data" );

		var typeIds = new HashSet<int>();
		foreach ( var path in GameData.FindFiles( ".sam" ) )
		{
			if ( int.TryParse( new SettingsFile( FileSystem.OpenRead( path ) )["Info.Id"], out var id ) )
				typeIds.Add( id );
		}

		var failures = new List<string>();
		foreach ( var path in saves )
		{
			try
			{
				// Reading checks that the things end exactly at the World module's tag
				var save = new SaveFile( FileSystem.OpenRead( path ) );
				if ( save.WorldVersion != 2 || save.Map.All( x => x.Type == -1 ) )
					failures.Add( $"{path}: version {save.WorldVersion}" );

				foreach ( var unknown in save.Objects.Where( x => !typeIds.Contains( x.TypeId ) ) )
					failures.Add( $"{path}: object type {unknown.TypeId}" );

				if ( !save.Objects.Any() || save.Things.Count( x => x.Model == SaveFile.ThingModel.BankAccount ) != 1 )
					failures.Add( $"{path}: {save.Objects.Count()} objects" );
			}
			catch ( Exception e )
			{
				failures.Add( $"{path}: {e.Message}" );
			}
		}

		Assert.AreEqual( 0, failures.Count, string.Join( "\n", failures ) );
	}
}
