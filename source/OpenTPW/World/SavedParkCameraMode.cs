using System.Text.Json;

namespace OpenTPW;

/// <summary>
/// Camera over a loaded park: a fixed look-down at <see cref="Target"/>, or a pose read from a running retail game
/// (<see cref="FixedViewPath"/>, written by <c>tools\read-park-view.ps1</c>) for same-view comparison.
/// </summary>
public sealed class SavedParkCameraMode : CameraMode
{
	public static Vector3 Target { get; set; }

	/// <summary>JSON from the retail park camera; when set it replaces the default look-down.</summary>
	public static string? FixedViewPath { get; set; }

	private readonly FixedView? fixedView = ReadFixedView();

	public override void Update()
	{
		if ( fixedView != null )
		{
			Position = FromRetail( fixedView.Position! );
			Rotation = Rotation.LookAt( FromRetail( fixedView.Forward! ), FromRetail( fixedView.Up! ) );
			FieldOfView = fixedView.VerticalFieldOfViewDegrees;
			return;
		}
		Position = Target + new Vector3( 0, -100, 90 );
		Rotation = Rotation.LookAt( Target - Position );
		FieldOfView = 65;
	}

	/// <summary>
	/// Rows of the retail park camera matrix US 0x790990 (Park_UpdateCamera (US 0x42b1c0)): up at +0x10, forward at
	/// +0x20, position at +0x30, in retail Y-up world units.
	/// </summary>
	private sealed record FixedView( int FormatVersion, string? CoordinateSystem, float[]? Position, float[]? Forward,
		float[]? Up, float VerticalFieldOfViewDegrees );

	private static FixedView? ReadFixedView()
	{
		if ( string.IsNullOrWhiteSpace( FixedViewPath ) ) return null;
		var view = JsonSerializer.Deserialize<FixedView>( File.ReadAllText( FixedViewPath ),
			new JsonSerializerOptions { PropertyNameCaseInsensitive = true } );
		if ( view == null || view.FormatVersion != 1 || view.CoordinateSystem != "retail-y-up" )
			throw new InvalidDataException( "Fixed park view requires formatVersion 1 and coordinateSystem retail-y-up." );
		if ( !Valid( view.Position ) || !Valid( view.Forward ) || !Valid( view.Up ) ||
			!float.IsFinite( view.VerticalFieldOfViewDegrees ) || view.VerticalFieldOfViewDegrees <= 0 || view.VerticalFieldOfViewDegrees >= 180 )
			throw new InvalidDataException( "Fixed park view requires finite position/forward/up vectors and a vertical field of view between 0 and 180 degrees." );
		Log.Info( $"Fixed park view: {FixedViewPath}" );
		return view;
	}

	private static bool Valid( float[]? vector ) => vector is { Length: 3 } && vector.All( float.IsFinite );
	// SavedPark maps engine (x,y,z) to this renderer's (x,z,y), as the lobby does.
	private static Vector3 FromRetail( float[] vector ) => new( vector[0], vector[2], vector[1] );
}
