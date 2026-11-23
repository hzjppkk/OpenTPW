namespace OpenTPW;

/// <summary>
/// Which park a lobby entry opens. Retail leaves the lobby through System_UpdateStateMachine (US 0x54e360) states
/// 2 -> 3 -> 9 -> 15 -> 10; state 9 loads the level from <c>levels\&lt;level&gt;</c> and then, outside online play,
/// the player's park through FUN_005accf0 (US 0x5accf0).
/// </summary>
public static class ParkEntry
{
	/// <summary>
	/// The player's park save for <paramref name="levelName"/>, a path in <see cref="SaveFileSystem"/>, or null when the
	/// folder has none. FUN_005accf0 (US 0x5accf0) lists <c>&lt;player&gt;\&lt;level&gt;\*.TPW*</c> (pattern US 0x747828 +
	/// 0x7479f8), skips directories (FUN_005c5230 (US 0x5c5230)) and keeps the newest by <c>ftLastWriteTime</c>
	/// (FUN_00619bc0 (US 0x619bc0) copies it to entry +8; FUN_005f5bc0 (US 0x5f5bc0) compares). A later entry replaces the
	/// kept one only when strictly newer, so ties go to the first in listing order.
	/// </summary>
	public static string? FindSave( LobbyPlayerProfile player, string levelName )
	{
		var folder = $"{player.Directory.TrimEnd( '/', '\\' )}/{levelName}";
		if ( !SaveFileSystem.DirectoryExists( folder ) ) return null;

		string? newest = null;
		DateTime newestTime = default;
		foreach ( var path in SaveFileSystem.GetFiles( folder ) )
		{
			// FindFirstFileA matches "*.TPW*" against the long name: the extension starts with ".TPW".
			if ( !Path.GetExtension( path ).StartsWith( ".TPW", StringComparison.OrdinalIgnoreCase ) ) continue;
			var time = SaveFileSystem.GetModifiedTime( path );
			if ( newest == null || time > newestTime ) (newest, newestTime) = (path, time);
		}
		return newest;
	}
}
