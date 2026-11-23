#if DEBUG
using System.Text.Json;

namespace OpenTPW;

/// <summary>
/// Opt-in check of lobby -> park entry through the production callbacks: an existing profile, the island the camera is on,
/// the full entry flight, then the swap done by the host. Reads saves only; never writes player data.
/// </summary>
internal sealed class ParkEntryAcceptance
{
	private readonly Level lobby;
	private readonly string output;
	private readonly List<string> checks = new();
	private readonly double beginning = Time.Now;
	private double changed = Time.Now;
	private int stage;
	private string? expectedSave;

	internal ParkEntryAcceptance( Level lobby, string output )
	{
		this.lobby = lobby;
		this.output = Path.GetFullPath( output );
		Directory.CreateDirectory( this.output );
	}

	private void Next( int value ) { stage = value; changed = Time.Now; }

	private void Check( bool value, string description )
	{
		if ( !value ) throw new InvalidOperationException( $"Park entry acceptance failed: {description}" );
		checks.Add( description ); Log.Info( $"Park entry acceptance: {description}" );
	}

	internal void Update()
	{
		if ( Time.Now - beginning > 120 ) throw new TimeoutException( $"Park entry acceptance timed out at stage {stage}" );
		double elapsed = Time.Now - changed;
		switch ( stage )
		{
			case 0 when elapsed > 0.5:
				int slot = Array.FindIndex( LobbyPlayerProfiles.Read(), profile => profile != null );
				if ( slot < 0 ) throw new InvalidOperationException( "Park entry acceptance needs an existing test profile" );
				lobby.PlayerMenu!.Select( slot );
				Check( lobby.Navigation!.Active, "existing profile opens island page" );
				Next( 1 ); break;
			case 1 when elapsed > 3:
				var navigation = lobby.Navigation!;
				Check( navigation.CanEnter, $"{navigation.Island.ThemeName} can be entered" );
				expectedSave = ParkEntry.FindSave( lobby.SelectedPlayer!, navigation.Island.ThemeName );
				Check( navigation.Enter(), "entry starts" );
				Next( 2 ); break;
			case 2 when Level.Current != lobby && Level.Current != null:
				var park = Level.Current;
				Check( park.Lobby == null && park.Navigation == null, "the lobby scene is gone after the entry flight" );
				Check( !Entity.All.Any( entity => entity.Level == lobby ), "no lobby entity survives the swap" );
				Check( Camera.CurrentMode is SavedParkCameraMode, "the park camera takes over" );
				Log.Info( $"Park entry acceptance: entered with {expectedSave ?? "no save"}" );
				Next( 3 ); break;
			case 3 when elapsed > 3:
				FrameCapture.SaveBmp( Path.Join( output, "park-entered_opentpw.bmp" ) );
				File.WriteAllText( Path.Join( output, "acceptance.json" ), JsonSerializer.Serialize(
					new { passed = true, save = expectedSave, checks }, new JsonSerializerOptions { WriteIndented = true } ) );
				Log.Info( "Park entry acceptance PASS" );
				Window.Current.Close(); Next( 4 ); break;
		}
	}
}
#endif
