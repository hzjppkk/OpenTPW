using ICSharpCode.SharpZipLib.Zip.Compression.Streams;

namespace OpenTPW;

public record struct TextureData( int Width, int Height, byte[] Data );

/// <summary>
/// How retail draws a WCT texture's alpha. Texture_LoadImage (US 0x574bd0) flags a file 0x24 without an alpha chunk,
/// 0x25 with one and header byte 1 clear, 0x27 with byte 1 set; Render_SpriteTextureFlags (US 0x590c40) turns these
/// into the states 0x1256, 0x2756 and 0x556. Render_SetD3dState (US 0x567620) tests alpha GREATEREQUAL (ALPHAFUNC 7,
/// US 0x567301) against 1/16 or, with state bit 0x200, 15/16 (US 0x7012d8), and blends SRCALPHA/INVSRCALPHA.
/// </summary>
public enum WctAlphaTest
{
	/// <summary>No alpha chunk: drawn opaque (state 0x1256).</summary>
	None,
	/// <summary>Byte 1 set: texels below 1/16 are dropped, the rest blend (state 0x556).</summary>
	Low,
	/// <summary>Byte 1 clear: texels below 15/16 are dropped (state 0x2756); in ARGB4444 only full alpha passes.</summary>
	High
}

public partial class TextureFile : BaseFormat
{
	public TextureData Data { get; set; }

	public WctAlphaTest AlphaTest { get; private set; }

	static float ComputeDequantizationScaleY( int n ) => 1.0f - ((float)n * -0.5f);
	static float ComputeDequantizationScaleCbCr( int n ) => 1.0f - ((float)n * -0.25f);
	static float ComputeDequantizationScaleA( int n ) => (float)n + 1.0f;

	public TextureFile( Stream stream )
	{
		ReadFromStream( stream );
	}

	public TextureFile( string path )
	{
		ReadFromFile( path );
	}

	protected override void ReadFromStream( Stream stream )
	{
		if ( stream == null )
		{
			Data = new TextureData( 1, 1, new byte[] { 255, 0, 255, 255 } );
			return;
		}

		using var binaryReader = new BinaryReader( stream );

		//
		// Read header
		//
		var fileData = new TextureFileData()
		{
			Type = (WctType)binaryReader.ReadByte(),
			HasAlphaChannel = binaryReader.ReadByte() == 0x01,
			BitsPerPixel = binaryReader.ReadByte(),
			Version = binaryReader.ReadByte(),
			Width = binaryReader.ReadInt16(),
			Height = binaryReader.ReadInt16(),
			YChannelQuantizationScale = binaryReader.ReadInt16(),
			CbChannelQuantizationScale = binaryReader.ReadInt16(),
			CrChannelQuantizationScale = binaryReader.ReadInt16(),
			AChannelQuantizationScale = binaryReader.ReadInt16(),

			ColorChunkSize = binaryReader.ReadInt32(),
			AlphaChunkSize = binaryReader.ReadInt32(),

			Checksum = binaryReader.ReadInt32()
		};
		if ( fileData.Type is not (WctType.ZlibPacked or WctType.LzssInterleaved) )
			throw new InvalidDataException( $"Unsupported WCT type: {(byte)fileData.Type:X2}" );

		//
		// Read blocks
		//

		// Color
		if ( fileData.ColorChunkSize == 0 )
			throw new InvalidDataException( "Texture does not have color data" );

		fileData.ColorChunk = binaryReader.ReadBytes( fileData.ColorChunkSize );

		// Alpha: Wct_ReadHeader (US 0x564c00) reads the alpha chunk for every 32-bit file, and the decoder applies it whenever
		// it is there (US 0x595920). Header byte 1 does not gate it; it only picks the transparency class (Texture_LoadImage,
		// US 0x574bd0: 0 -> 0x25, else 0x27).
		bool hasAlpha = fileData.BitsPerPixel == 32 && fileData.AlphaChunkSize > 0;
		AlphaTest = !hasAlpha ? WctAlphaTest.None : fileData.HasAlphaChannel ? WctAlphaTest.Low : WctAlphaTest.High;
		if ( hasAlpha )
			fileData.AlphaChunk = binaryReader.ReadBytes( fileData.AlphaChunkSize );

		//
		// Decompress blocks
		//
		var alphaData = Array.Empty<byte>();
		var colorData = Decompress( fileData.ColorChunk );

		if ( hasAlpha )
			alphaData = Decompress( fileData.AlphaChunk );

		//
		// Decode image
		//
		var size = (int)Math.Max( GetAlignedSize( (uint)Math.Max( fileData.Height, fileData.Width ) ), 8 );

		var outputY = Enumerable.Repeat( 0f, size * size ).ToList();
		var outputCb = Enumerable.Repeat( 0f, size * size ).ToList();
		var outputCr = Enumerable.Repeat( 0f, size * size ).ToList();
		var outputA = Enumerable.Repeat( 255f, size * size ).ToList();

		var state = new ImageDecodeState( size );
		// Texture_DispatchCompression (US 0x592060) dispatches 0x12 to Texture_DecodePackedRows (US 0x593ab0) (packed row coefficients),
		// and 0x13 to Texture_DecodeInterleaved (US 0x595920) (interleaved). Both reconstruct the full native size.
		bool packed = fileData.Type == WctType.ZlibPacked;
		DecodeChannel( ref state, size, ref colorData, ref outputY, ComputeDequantizationScaleY( fileData.YChannelQuantizationScale ), packed );
		DecodeChannel( ref state, size / 2, ref colorData, ref outputCb, ComputeDequantizationScaleCbCr( fileData.CbChannelQuantizationScale ), packed );
		DecodeChannel( ref state, size / 2, ref colorData, ref outputCr, ComputeDequantizationScaleCbCr( fileData.CrChannelQuantizationScale ), packed );

		if ( hasAlpha )
			DecodeChannel( ref state, size, ref alphaData, ref outputA, ComputeDequantizationScaleA( fileData.AChannelQuantizationScale ), packed );

		uint alignedWidth = GetAlignedSize( (uint)fileData.Width );
		uint alignedHeight = GetAlignedSize( (uint)fileData.Height );

		var outputBytes = Enumerable.Repeat( 0f, fileData.Width * fileData.Height * 4 ).ToList();

		for ( int y = 0; y < fileData.Height; y++ )
		{
			for ( int x = 0; x < fileData.Width; x++ )
			{
				// Convert from ycbcr to rgb
				float cy = outputY[y * size + x];
				float cb = outputCb[((y / 2) * (size / 2) + (x / 2))];
				float cr = outputCr[((y / 2) * (size / 2) + (x / 2))];

				float r = cy + 1.402f * (cr);
				float g = cy - 0.344136f * (cb) - 0.714136f * (cr);
				float b = cy + 1.772f * (cb);

				// Alpha channel remains untouched..
				float a = outputA[y * size + x];

				outputBytes[((y * fileData.Width + x) * 4)] = r;
				outputBytes[((y * fileData.Width + x) * 4) + 1] = g;
				outputBytes[((y * fileData.Width + x) * 4) + 2] = b;
				outputBytes[((y * fileData.Width + x) * 4) + 3] = a;
			}
		}

		List<byte> textureData = Enumerable.Repeat( (byte)0, fileData.Width * fileData.Height * 4 ).ToList();
		for ( int i = 0; i < outputBytes.Count; i++ )
		{
			textureData[i] = (byte)outputBytes[i].Clamp( 0, 255 );
		}

		Data = new TextureData( fileData.Width, fileData.Height, textureData.ToArray() );
	}

	private static byte[] Decompress( byte[] data )
	{
		// Check if the file contains 'BILZ' as the first 4 bytes - if so then it is a zlib
		// compressed chunk
		if ( data[0] == 0x42 && data[1] == 0x49 && data[2] == 0x4C && data[3] == 0x5A )
			return DecompressZLIB( data );

		// Not zlib, so must be data compressed with LZSS
		return DecompressLZSS( data );
	}

	private static byte[] DecompressZLIB( byte[] data )
	{
		/*
		 * Theme Park World uses ZLIB 1.1.3
		 * We can therefore deduce that the custom ZLIB header is as follows:
		 * - 4 bytes: "BILZ" magic number
		 * - 4 bytes: decompressed size
		 * - 4 bytes: stream size
		 * - 4 bytes: Constant - MAX_WBITS (15) - from zlib
		 * - 4 bytes: Constant - DEF_MEM_LEVEL (9) - from zlib
		 * - 4 bytes: Unused
		 * - 4 bytes: Unused 
		 */

		// We don't need to use any of this data - so we'll just skip it entirely
		data = data[0x1C..]; // Unused data

		const int maxSize = 256 * 256 * 3 + 128 * 128 * 3 + 128 * 128 * 3 + 256 * 256 * 3;
		using var outputStream = new MemoryStream( maxSize );
		using var outputWriter = new BinaryWriter( outputStream );
		{
			using var inputStream = new MemoryStream( data );
			using var compressed = new InflaterInputStream( inputStream );
			compressed.CopyTo( outputStream );
		}

		return outputStream.ToArray();
	}

	private static byte[] DecompressLZSS( byte[] data )
	{
		/*					Y (full)      + Cb (half)     + Cr (half)     + Alpha (full) */
		const int maxSize = 256 * 256 * 3 + 128 * 128 * 3 + 128 * 128 * 3 + 256 * 256 * 3;
		using var outputStream = new MemoryStream( maxSize );
		using var outputWriter = new BinaryWriter( outputStream );

		var blockReader = new BitReader( data );
		if ( !LZSS.Decompress( blockReader, outputWriter ) )
		{
			throw new Exception( "LZSS failed to decompress" );
		}

		return outputStream.ToArray();
	}
}
