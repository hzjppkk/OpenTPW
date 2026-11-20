using System.Text;

namespace OpenTPW;

internal sealed class BFSTReader : BaseFormat
{
	private ExpandedMemoryStream memoryStream;
	public byte[] buffer;

	private readonly BFMUReader LookupTable;

	public BFSTReader( string path )
	{
		LookupTable = new BFMUReader( GameLanguage.Path( "MBToUni.dat" ) );
		ReadFromFile( path );
	}

	public BFSTReader( Stream stream, BFMUReader? lookup = null )
	{
		// A process can read more than one language pack; a static first-language lookup corrupts later reads.
		LookupTable = lookup ?? new BFMUReader( GameLanguage.Path( "MBToUni.dat" ) );
		ReadFromStream( stream );
	}
	public void Dispose()
	{
		memoryStream.Dispose();
	}

	protected override void ReadFromStream( Stream stream )
	{
		// Set up read buffer
		var tempStreamReader = new StreamReader( stream );
		var fileLength = (int)tempStreamReader.BaseStream.Length;

		buffer = new byte[fileLength];
		tempStreamReader.BaseStream.ReadExactly( buffer, 0, fileLength );
		tempStreamReader.Close();

		memoryStream = new ExpandedMemoryStream( buffer );

		ReadFile();
	}

	public string[] ReadFile()
	{
		memoryStream.Seek( 0, SeekOrigin.Begin );

		/*	
		Header
			4 bytes: Magic number - "BFST"
			4 bytes: Unknown
			4 bytes: String count
			
		#For each string
			4 bytes - String offset (from the end of the string count)
			
		#For each string (at offset)
			1 byte - Unknown, always 0x01
			3 bytes - String length
			n bytes - Each character, specified with an offset in a BFMU file.
			4 bytes - Padding (may be longer?)
		*/

		var magicNumber = memoryStream.ReadString( 4 );

		if ( magicNumber != "BFST" )
			throw new Exception( $"Magic number did not match: {magicNumber}" );

		//Unknown
		_ = memoryStream.ReadInt32();


		//String Count
		var stringCount = memoryStream.ReadInt32();

		//Save Pos and create
		var initialMemPos = memoryStream.Position;
		List<string> outputList = new List<string>();
		var partsList = new List<StringPart[]>();

		for ( int i = 0; i < stringCount; i++ )
		{
			// Go to next offset based on iteration
			memoryStream.Seek( 4 * (i), SeekOrigin.Current );

			// Find offset number
			int offset = memoryStream.ReadInt32();

			// go to offset address
			// need to account offset for inital 12 bytes
			memoryStream.Seek( offset + 12, SeekOrigin.Begin );

			outputList.Add( ReadParts( out var parts ) );
			partsList.Add( parts );

			// Go back to intial position
			memoryStream.Seek( initialMemPos, SeekOrigin.Begin );

		}

		Parts = partsList.ToArray();
		return outputList.ToArray();
	}

	/// <summary>Every entry as its blocks; see <see cref="StringPart"/>.</summary>
	public StringPart[][] Parts { get; private set; } = [];

	/// <summary>
	/// Reads one entry as blocks until a zero word. Each block starts with a word whose low byte is its kind: 1 is text
	/// (24-bit byte length above it, the codes padded to four bytes), 2 an argument slot (its number above it). A plain
	/// string is one text block (String_GetPlainText, TPI 0x8935a0, accepts only that shape); empty entries are a lone
	/// zero word (e.g. #140 in the Traditional Chinese TAG_SYSTEM.str). Returns the first block's text, which is what
	/// <see cref="StringFile.Entries"/> has always held.
	/// </summary>
	private string ReadParts( out StringPart[] parts )
	{
		var list = new List<StringPart>();
		// The end of the data also ends an entry, as for the last entry of a table without a closing zero word.
		while ( memoryStream.Length - memoryStream.Position >= 4 )
		{
			int kind = memoryStream.ReadByte();
			int value = memoryStream.ReadByte() | (memoryStream.ReadByte() << 8) | (memoryStream.ReadByte() << 16);
			if ( kind == 0 && value == 0 ) break;
			if ( kind == 1 )
			{
				var codes = memoryStream.ReadBytes( value );
				memoryStream.Seek( (4 - (value & 3)) & 3, SeekOrigin.Current );
				list.Add( new StringPart( LookupTable.Decode( codes ), -1 ) );
			}
			else if ( kind == 2 )
				list.Add( new StringPart( null, value ) );
			else
				throw new InvalidDataException( $"Unknown string block kind {kind} @ Pos:{memoryStream.Position - 4}" );
		}
		parts = [.. list];
		return list.Count > 0 && list[0].Text is { } first ? first : "";
	}
}
