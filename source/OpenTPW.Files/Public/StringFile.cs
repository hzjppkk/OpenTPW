namespace OpenTPW;

/// <summary>One block of a BFST entry: literal <see cref="Text"/>, or the slot of argument <see cref="Argument"/> when the text is null.</summary>
public readonly record struct StringPart( string? Text, int Argument );

/// <summary>A BFST string table (.str).</summary>
public sealed class StringFile : BaseFormat
{
	private readonly BFMUReader? lookup;

	/// <summary>Each entry's first text block: the whole string for plain entries, only the lead-in for templates.</summary>
	public string[] Entries { get; private set; } = [];

	/// <summary>Each entry's blocks, so templates such as "{1} of {2} challenges completed" keep their argument slots.</summary>
	public StringPart[][] Parts { get; private set; } = [];

	public StringFile( string path )
	{
		ReadFromFile( path );
	}

	public StringFile( Stream stream )
	{
		ReadFromStream( stream );
	}

	/// <summary>Reads a table with its language's explicit code page, independent of the global data mount.</summary>
	public StringFile( Stream stream, BFMUReader lookup )
	{
		this.lookup = lookup;
		ReadFromStream( stream );
	}

	public string this[int val] => Entries[val];

	/// <summary>
	/// Entry <paramref name="index"/> with argument slot n replaced by <paramref name="args"/>[n]. A slot without an
	/// argument is an error, since the game always supplies every slot its template names.
	/// </summary>
	public string Format( int index, params string[] args )
	{
		var text = new System.Text.StringBuilder();
		foreach ( var part in Parts[index] )
		{
			if ( part.Text != null ) text.Append( part.Text );
			else if ( part.Argument < args.Length ) text.Append( args[part.Argument] );
			else throw new ArgumentException( $"String {index} uses argument {part.Argument}, {args.Length} given" );
		}
		return text.ToString();
	}

	protected override void ReadFromStream( Stream stream )
	{
		var reader = new BFSTReader( stream, lookup );
		Entries = reader.ReadFile();
		Parts = reader.Parts;
	}
}
