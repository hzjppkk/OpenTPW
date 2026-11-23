using OpenTPW.Park;

namespace OpenTPW;

/// <summary>
/// The ground of a level: one textured quad per drawn cell of <see cref="TerrainCells"/> (Terrain_DrawCells,
/// US 0x56f670), with the save's tiles already written into the cells. Cells the terrain hides (water, ground under
/// buildings and queue pieces) get no quad; the water itself is part of the level's own models.
/// </summary>
public class Terrain : ModelEntity
{
	/// <summary>The shader's texture slots per material; a level with more ground textures gets one entity per 16.</summary>
	private const int SlotsPerMaterial = 16;

	/// <summary>
	/// Retail Terrain_DrawCells (US 0x56f670) clears transparency bit 0x10 and sets opaque bit 0x100 on terrain batches
	/// (*puVar9 = (*puVar9 & ~0x10) | 0x100) so path edge texels draw without alpha discard. The models sharing test.shader
	/// pass their MD2 material flags, which use only bits 0x1-0x40 in all 2057 retail models, so 0x100 cannot collide.
	/// </summary>
	private const uint OpaqueTerrainFlag = 0x100;

	private readonly List<ModelEntity> batches = [];

	/// <param name="cells">The level heightfield's cells with the park's tiles applied.</param>
	/// <param name="textureDirectories">Folders searched in order for a ground texture's <c>.wct</c>: path tiles come from
	/// <c>pathtex</c> (Terrain_AddTctFrames, US 0x46e130), the level's own frames from <c>textures</c>.</param>
	public Terrain( string levelName, ModelFile.HeightfieldData heightfield, TerrainCells cells )
	{
		var directories = new[] { "pathtex", "textures" }.Select( x => $"levels/{levelName}/terrain/{x}" ).ToArray();
		var files = directories.Select( x => FileSystem.GetFiles( x ) ).ToArray();

		string? Find( string stem ) => files.SelectMany( x => x ).FirstOrDefault(
			x => Path.GetFileNameWithoutExtension( x ).Equals( stem, StringComparison.OrdinalIgnoreCase ) );

		var slots = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( int z = 0; z < heightfield.Depth; z++ )
			for ( int x = 0; x < heightfield.Width; x++ )
				if ( cells.IsDrawn( x, z ) )
					slots.TryAdd( cells.TextureAt( x, z ), slots.Count );

		for ( int batch = 0; batch * SlotsPerMaterial < slots.Count; batch++ )
		{
			var stems = slots.Where( x => x.Value / SlotsPerMaterial == batch ).Select( x => x.Key ).ToList();
			var textures = stems.Select( stem =>
			{
				var path = Find( stem );
				if ( path == null )
					Log.Warning( $"Ground texture '{stem}' of {levelName} was not found" );
				return path == null ? Texture.Missing : new Texture( path, TextureFlags.Repeat );
			} ).ToList();
			while ( textures.Count < SlotsPerMaterial )
				textures.Add( Texture.Missing );

			var material = new Material<ObjectUniformBuffer>( "content/shaders/test.shader" );
			material.Set( "Color", [.. textures] );

			var vertices = new List<Vertex>();
			var indices = new List<uint>();
			for ( int z = 0; z < heightfield.Depth; z++ )
			{
				for ( int x = 0; x < heightfield.Width; x++ )
				{
					if ( !cells.IsDrawn( x, z ) || slots[cells.TextureAt( x, z )] / SlotsPerMaterial != batch )
						continue;

					int slot = slots[cells.TextureAt( x, z )] % SlotsPerMaterial;
					var uvs = cells.CornerUvs( x, z );
					uint first = (uint)vertices.Count;
					vertices.Add( Corner( heightfield, x, z, uvs[0], slot ) );
					vertices.Add( Corner( heightfield, x + 1, z, uvs[1], slot ) );
					vertices.Add( Corner( heightfield, x + 1, z + 1, uvs[2], slot ) );
					vertices.Add( Corner( heightfield, x, z + 1, uvs[3], slot ) );

					// Two triangles meeting along the cell's diagonal; the winding is flipped from the engine's because the
					// game's Y-up world is drawn here with Z up.
					indices.AddRange( cells.SplitsThroughOrigin( x, z )
						? [first, first + 2, first + 1, first, first + 3, first + 2]
						: [first + 1, first + 3, first + 2, first + 1, first, first + 3] );
				}
			}

			var model = new Model( [.. vertices], [.. indices], material );
			if ( batch == 0 )
			{
				Model = model;
				Rotation = System.Numerics.Quaternion.Identity;
			}
			else
			{
				batches.Add( new ModelEntity { Model = model, Rotation = System.Numerics.Quaternion.Identity } );
			}
		}
	}

	/// <summary>
	/// A corner in engine axes (X, Z, Y up in the game becomes X, Y, Z up here).
	/// </summary>
	private static Vertex Corner( ModelFile.HeightfieldData heightfield, int x, int z, System.Numerics.Vector2 texCoords, int slot )
	{
		float HeightAt( int cx, int cz ) => heightfield.HeightAt( Math.Clamp( cx, 0, heightfield.Width ), Math.Clamp( cz, 0, heightfield.Depth ) );

		var normal = new Vector3(
			(HeightAt( x - 1, z ) - HeightAt( x + 1, z )) / (2 * heightfield.CellSizeX),
			(HeightAt( x, z - 1 ) - HeightAt( x, z + 1 )) / (2 * heightfield.CellSizeZ),
			1 ).Normal;

		return new Vertex()
		{
			Position = new Vector3( x * heightfield.CellSizeX, z * heightfield.CellSizeZ, heightfield.HeightAt( x, z ) ),
			Normal = normal,
			TexCoords = new Vector2( texCoords.X, texCoords.Y ),
			TexIndex = slot,
			MatFlags = OpaqueTerrainFlag
		};
	}
}
