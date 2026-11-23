using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace OpenTPW.Tests;

[TestClass]
[DoNotParallelize]
public class ParkEntryTests
{
	private static string? WithSaveFolder( Action<string> populate, Func<LobbyPlayerProfile, string?> find )
	{
		var root = Path.Combine( Path.GetTempPath(), $"opentpw-entry-{Guid.NewGuid():N}" );
		var player = Path.Combine( root, "users", "1Tester" );
		Directory.CreateDirectory( Path.Combine( player, "jungle" ) );
		var previous = SaveFileSystem;
		try
		{
			populate( Path.Combine( player, "jungle" ) );
			SaveFileSystem = new BaseFileSystem( root );
			var result = find( new LobbyPlayerProfile( 0, "Tester", player ) );
			return result == null ? null : Path.GetFileName( result );
		}
		finally
		{
			SaveFileSystem = previous;
			Directory.Delete( root, true );
		}
	}

	private static void Write( string folder, string name, DateTime written )
	{
		var path = Path.Combine( folder, name );
		File.WriteAllBytes( path, [] );
		File.SetLastWriteTimeUtc( path, written );
	}

	[TestMethod]
	public void NewestTpwFileWinsAcrossSaveAndStartingPark()
	{
		var t = new DateTime( 2001, 1, 1, 0, 0, 0, DateTimeKind.Utc );
		var found = WithSaveFolder( folder =>
		{
			Write( folder, "easymode.TPWI", t );
			Write( folder, "New Save.TPWS", t.AddHours( 2 ) );
			Write( folder, "autosave.TPWS", t.AddHours( 1 ) );
			// Not matched by *.TPW*: the restart point and other files, even when newer.
			Write( folder, "restart.INTS", t.AddHours( 5 ) );
			Write( folder, "notes.txt", t.AddHours( 6 ) );
			Directory.CreateDirectory( Path.Combine( folder, "dir.TPWS" ) );
		}, player => ParkEntry.FindSave( player, "jungle" ) );
		Assert.AreEqual( "New Save.TPWS", found );
	}

	[TestMethod]
	public void NewPlayerEntersTheCopiedStartingPark()
	{
		var found = WithSaveFolder( folder => Write( folder, "easymode.TPWI", DateTime.UtcNow ),
			player => ParkEntry.FindSave( player, "jungle" ) );
		Assert.AreEqual( "easymode.TPWI", found );
	}

	[TestMethod]
	public void FolderWithoutParkFileOrMissingThemeHasNoSave()
	{
		Assert.IsNull( WithSaveFolder( folder => Write( folder, "restart.INTS", DateTime.UtcNow ),
			player => ParkEntry.FindSave( player, "jungle" ) ) );
		Assert.IsNull( WithSaveFolder( _ => { }, player => ParkEntry.FindSave( player, "space" ) ) );
	}
}
