using System.Buffers.Binary;
using System.Text;
using OpenTPW.Park;

namespace OpenTPW;

/// <summary>
/// Resolves save object type ids against the current theme's object settings: the shared <see cref="ObjectCatalog"/>
/// (<c>OpenTPW.Park</c>) filled from every object <c>.sam</c> under the level's folder in the game's file system.
/// </summary>
public sealed class ParkObjectCatalog
{
	public ObjectCatalog Catalog { get; } = new();

	/// <summary>Problems met while scanning (unreadable definitions); a definition that fails is left out, not fatal.</summary>
	public List<string> Warnings { get; } = [];

	public ParkObjectCatalog( string levelName )
	{
		var pending = new Stack<string>();
		pending.Push( $"levels/{levelName}" );
		while ( pending.Count > 0 )
		{
			var directory = pending.Pop();
			foreach ( var child in FileSystem.GetDirectories( directory ) )
				pending.Push( child );

			var files = FileSystem.GetFiles( directory );
			foreach ( var path in files.Where( x => x.EndsWith( ".sam", StringComparison.OrdinalIgnoreCase ) ) )
			{
				SamInfo? info;
				try
				{
					// .sam text is 8-bit; Latin-1 keeps every byte.
					info = SamInfo.Parse( Encoding.Latin1.GetString( FileSystem.ReadAllBytes( path ) ), ShapeCharacters.ThemeParkWorld );
				}
				catch ( InvalidDataException e )
				{
					Warnings.Add( $"{path}: {e.Message}" );
					continue;
				}
				if ( info == null )
					continue;

				var stem = Path.GetFileNameWithoutExtension( path );
				var model = files.FirstOrDefault( x => Path.GetFileName( x ).Equals( stem + ".md2", StringComparison.OrdinalIgnoreCase ) );
				if ( model == null )
					continue;

				var (width, depth) = Size( info, files, stem );
				Catalog.Add( new ObjectType( info, directory, model, width, depth ) );
			}
		}
	}

	public ObjectType? Find( int id ) => Catalog.Find( id );

	/// <summary>
	/// A coaster type's trains and cars per train from the <c>coaster.sam</c> beside its definition; null for other types.
	/// Save_LoadCoasters (US 0x437b60) reads that many train and car records per coaster.
	/// </summary>
	public (int Trains, int CarsPerTrain)? CoasterTrains( int id )
	{
		if ( Find( id ) is not { } type )
			return null;
		var path = FileSystem.GetFiles( type.Source )
			.FirstOrDefault( x => Path.GetFileName( x ).Equals( "coaster.sam", StringComparison.OrdinalIgnoreCase ) );
		if ( path == null )
			return null;

		int? trains = null, cars = null;
		foreach ( var line in Encoding.Latin1.GetString( FileSystem.ReadAllBytes( path ) ).Split( '\n' ) )
		{
			var fields = line.Split( (char[]?)null, StringSplitOptions.RemoveEmptyEntries );
			if ( fields.Length < 2 || !int.TryParse( fields[1], out var value ) )
				continue;
			if ( fields[0].Equals( "sCoasterType.uiMaxTrains", StringComparison.OrdinalIgnoreCase ) ) trains = value;
			else if ( fields[0].Equals( "sTrainType.uiMaxCars", StringComparison.OrdinalIgnoreCase ) ) cars = value;
		}

		return trains is int t && cars is int c ? (t, c) : null;
	}

	/// <summary>
	/// The footprint size: the shape grid's, else the same stem's <c>.hmp</c> header (words 4 and 5; equal to the grid's for
	/// every object but the gates, which are fixed items). 1 × 1 when neither exists, reported in <see cref="Warnings"/>.
	/// </summary>
	private (int Width, int Depth) Size( SamInfo info, IReadOnlyList<string> files, string stem )
	{
		if ( info.Shape != null )
			return (info.Shape.Width, info.Shape.Depth);

		var hmp = files.FirstOrDefault( x => Path.GetFileName( x ).Equals( stem + ".hmp", StringComparison.OrdinalIgnoreCase ) );
		if ( hmp != null )
		{
			var data = FileSystem.ReadAllBytes( hmp );
			if ( data.Length >= 12 && BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 8 ) ) is var width and > 0
				&& BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 10 ) ) is var depth and > 0 )
				return (width, depth);
		}

		Warnings.Add( $"{stem}: object type {info.Id} has neither a shape grid nor a usable .hmp; sized 1 x 1" );
		return (1, 1);
	}
}
