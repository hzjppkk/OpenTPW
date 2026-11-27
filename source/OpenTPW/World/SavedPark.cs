using System.Numerics;
using OpenTPW.Park;

namespace OpenTPW;

/// <summary>
/// Static preview of the World module of a park save.
/// </summary>
public sealed class SavedPark
{
	/// <summary>The save as read, or null for a park entered without one; the park rules see it through <see cref="ParkSave"/>.</summary>
	public SaveFile? Save { get; }
	public Vector3 CameraTarget { get; }
	private readonly ParkTextureCatalog textureCatalog;
	private readonly Dictionary<string, Material<ObjectUniformBuffer>> materials = new();
	private Texture? missingTexture;

	/// <summary>The level's own starting park, <c>levels/&lt;level&gt;/Easymode.TPWI</c>.</summary>
	public SavedPark( string levelName ) : this( levelName, new SaveFile( $"levels/{levelName}/Easymode.TPWI" ) ) { }

	/// <summary>
	/// <paramref name="saveFile"/> placed on the level. Without a save only the level's terrain is built: retail loads no
	/// park file when the player's level folder has none (FUN_005accf0 (US 0x5accf0)).
	/// </summary>
	public SavedPark( string levelName, SaveFile? saveFile )
	{
		Save = saveFile;
		IParkSave? save = saveFile == null ? null : new ParkSave( saveFile );
		var catalog = new ParkObjectCatalog( levelName );
		foreach ( var warning in catalog.Warnings )
			Log.Warning( warning );
		textureCatalog = new ParkTextureCatalog( levelName );
		var terrainModel = new ModelFile( $"levels/{levelName}/terrain/base.md2" );
		var heightfield = terrainModel.Heightfield ?? throw new InvalidDataException( "The level has no heightfield" );

		// The ground: the level's cells with the save's tiles written in, as the game does after loading a save.
		var cells = new TerrainCells( heightfield, terrainModel.TextureNames, ReadTileTables( levelName ) );
		if ( save != null ) cells.Apply( save.MapTiles );
		_ = new Terrain( levelName, heightfield, cells );
		// The rest of base.md2 is the level's own scenery: entrance road and stations, verges, rivers with their
		// surface* water, cliffs and plants. Terrain_LoadBase (US 0x4504c0) loads the whole model for the park as for the
		// lobby; there is no sea plane around the map.
		DrawModel( terrainModel, $"levels/{levelName}/terrain", null );

		var fixedOrigin = FixedItemOrigin( levelName );
		var models = new Dictionary<string, ModelFile>( StringComparer.OrdinalIgnoreCase );
		var positions = new List<Vector3>();
		int placedObjects = 0;
		foreach ( var saved in save?.Objects ?? [] )
		{
			if ( catalog.Find( saved.TypeId ) is not { } type )
				throw new InvalidDataException( $"Unknown object type {saved.TypeId} in {levelName}" );

			// ParkObject_CreateMesh (US 0x4dd500) and its callers (US 0x4db510, 0x519189) never skip fixed items by TypeId.
			// Objects parked off the map (mTopLeft 0) are not placed.
			if ( ObjectPlacement.Place( heightfield, type, saved, fixedOrigin ) is not { } placed )
				continue;

			if ( !models.TryGetValue( type.Model, out var model ) )
				models[type.Model] = model = new ModelFile( type.Model );

			DrawModel( model, Path.GetDirectoryName( type.Model )!, placed, opaqueBase: !type.IsFixed );
			placedObjects++;
			// Fixed items sit at the level's origin cell and would pull the camera target off the park.
			if ( !type.IsFixed )
				positions.Add( new Vector3( placed.Translation.X, placed.Translation.Z, placed.Translation.Y ) );
		}

		// Queue pieces come from the level's queue.wad, one per queue cell.
		var queueDirectory = $"levels/{levelName}/queue";
		var queueModels = new Dictionary<int, ModelFile>();
		foreach ( var cell in save?.QueueCells ?? [] )
		{
			if ( cell.Tile >= QueuePieces.Models.Count )
			{
				Log.Warning( $"Skipping unknown queue piece tile {cell.Tile} at ({cell.X}, {cell.Z}) in {levelName}" );
				continue;
			}

			var path = $"{queueDirectory}/{QueuePieces.Models[cell.Tile]}.md2";
			if ( !queueModels.TryGetValue( cell.Tile, out var piece ) )
				queueModels[cell.Tile] = piece = new ModelFile( path );

			DrawModel( piece, queueDirectory, QueuePieces.Place( heightfield, cell ) );
		}

		DrawHoardings( levelName, heightfield );

		CameraTarget = positions.Count == 0 ? new Vector3( 480, 425, 0 )
			: positions.Aggregate( Vector3.Zero, (a, b) => a + b ) / positions.Count;
		Log.Trace( $"Placed {placedObjects} park objects on {levelName}" );
	}

	/// <summary>
	/// The level's <c>.tct</c> tile tables in the order the game passes the section names: <c>PathTex</c> then
	/// <c>QueueTex</c> (table US 0x74c8a8). A level without a <c>.tct</c> has no path tiles; that is reported.
	/// </summary>
	private static TileTables ReadTileTables( string levelName )
	{
		var path = FileSystem.GetFiles( $"levels/{levelName}/terrain" )
			.FirstOrDefault( x => x.EndsWith( ".tct", StringComparison.OrdinalIgnoreCase ) );
		if ( path == null )
		{
			Log.Warning( $"Level {levelName} has no .tct; paths are not drawn" );
			return new TileTables( [] );
		}
		return new TileTables( new TctFile( FileSystem.OpenRead( path ) ), "PathTex", "QueueTex" );
	}

	/// <summary>
	/// <c>MapInfo.FixedItemOriginX/Y</c> layered in retail <c>Level_LoadBalanceFiles</c> order (US 0x515725..0x515864):
	/// <c>levels/Standard.sam</c>, <c>levels/&lt;level&gt;/Standard.sam</c>, and (in easy mode, non-critical when absent)
	/// <c>levels/&lt;level&gt;/Easy_Standard.sam</c>. Missing keys default to 0 (globals US 0x785594/98).
	/// </summary>
	internal static (int X, int Z) FixedItemOrigin( string levelName, bool easyMode = true ) =>
		LevelPoint( levelName, "MapInfo.FixedItemOriginX", "MapInfo.FixedItemOriginY", easyMode );

	/// <summary>An integer pair from the level's balance files, layered as for <see cref="FixedItemOrigin"/>; 0 when unset.</summary>
	private static (int X, int Z) LevelPoint( string levelName, string xKey, string zKey, bool easyMode = true )
	{
		int x = 0, z = 0;
		IEnumerable<string> paths = easyMode
			? ["levels/Standard.sam", $"levels/{levelName}/Standard.sam", $"levels/{levelName}/Easy_Standard.sam"]
			: ["levels/Standard.sam", $"levels/{levelName}/Standard.sam"];
		foreach ( var path in paths )
		{
			if ( !FileSystem.FileExists( path ) )
				continue;
			var settings = new SettingsFile( path );
			if ( int.TryParse( settings[xKey], out var ox ) )
				x = ox;
			if ( int.TryParse( settings[zKey], out var oz ) )
				z = oz;
		}
		return (x, z);
	}

	/// <summary>
	/// The park fence (<see cref="Hoardings"/>) from the level's <c>hoardings.sam</c> (read into US 0x784e30 by the loader at
	/// US 0x407ff0) and the FixedItemInfo entrances, with pieces from <c>&lt;level&gt;\hoarding</c>. A level without
	/// <c>hoardings.sam</c> has no fence; that is reported.
	/// </summary>
	private void DrawHoardings( string levelName, ModelFile.HeightfieldData heightfield )
	{
		var path = $"levels/{levelName}/Hoardings.sam";
		if ( !FileSystem.FileExists( path ) )
		{
			Log.Warning( $"Level {levelName} has no Hoardings.sam; the park has no fence" );
			return;
		}

		var clicks = Hoardings.Clicks( new SettingsFile( path ), path );
		var entranceA = LevelPoint( levelName, "FixedItemInfo.EntranceAPosX", "FixedItemInfo.EntranceAPosY" );
		var entranceB = LevelPoint( levelName, "FixedItemInfo.EntranceBPosX", "FixedItemInfo.EntranceBPosY" );
		var directory = $"levels/{levelName}/hoarding";
		var pieces = new Dictionary<string, ModelFile>();
		// A fixed seed keeps the fence the same between runs; the game's own draws are not reproduced.
		var cells = Hoardings.Lay( clicks, entranceA, entranceB, new Random( 0 ) );
		foreach ( var cell in cells )
		{
			var name = Hoardings.Models[cell.Piece];
			if ( !pieces.TryGetValue( name, out var piece ) )
				pieces[name] = piece = new ModelFile( $"{directory}/{name}.md2" );
			DrawModel( piece, directory, Hoardings.Place( heightfield, cell ) );
		}
		Log.Trace( $"Placed {cells.Count} hoarding pieces on {levelName}" );
	}

	/// <summary>
	/// Adds <paramref name="file"/> with its root node placed by <paramref name="placed"/>: each node's world transform is
	/// its local one times its parent's, the root's local replaced by <see cref="PlacedInstance.RootLocal"/>
	/// (MeshInstance_SetTransform, US 0x467030). Engine axes (Y up) become this renderer's (Z up) at the end.
	/// A null <paramref name="placed"/> keeps the authored root, as for the level model itself.
	/// </summary>
	/// <param name="opaqueBase">
	/// Draw the root node's mesh without texture alpha. Model_Register (US 0x4629d0) is passed option 0x2000 for every
	/// non-fixed object type (ObjectTypes_Add, US 0x413c10: 0xb24a9 or 0x4b24a9; fixed items get 0x50c00), and Mesh_SetMaterialsOpaque (US 0x46a550)
	/// then sets material byte 1 bit 0x08 on all of the base mesh's materials, which Render_ConvertMaterialFlags
	/// (US 0x581790) draws with the opaque state 0x1256. The floor textures' alpha-0 grass rim therefore shows its painted
	/// grass over the hidden cells. The base mesh is the instance's skirt mesh, else model +0x78; taking it as the root
	/// node is an inference that holds for the jungle rides checked (m_base, floor, jb_floor).
	/// </param>
	/// <summary>test.hlsl FLAG_OPAQUE: no alpha discard, written with alpha 1.</summary>
	private const uint OpaqueMaterial = 0x100;

	private void DrawModel( ModelFile file, string directory, PlacedInstance? placed, bool opaqueBase = false )
	{
		var nodes = file.Nodes;
		var worlds = new System.Numerics.Matrix4x4?[nodes.Count];
		System.Numerics.Matrix4x4 World( int index, int depth )
		{
			if ( worlds[index] is { } known )
				return known;

			var local = index == file.RootNodeIndex && placed != null ? placed.RootLocal( nodes[index].LocalTransform ) : nodes[index].LocalTransform;
			int parent = nodes[index].ParentIndex;
			// The depth bound breaks parent cycles in malformed files.
			return (worlds[index] = parent >= 0 && depth < 64 ? local * World( parent, depth + 1 ) : local).Value;
		}

		for ( int node = 0; node < nodes.Count; node++ )
		{
			if ( nodes[node].Mesh is not { } mesh || mesh.Vertices.Length == 0 || mesh.Indices.Length == 0 )
				continue;

			var world = World( node, 0 );
			var paths = new string?[16];
			for ( int i = 0; i < paths.Length; i++ )
			{
				string? name = i < mesh.Materials.Length ? mesh.Materials[i].Name : null;
				paths[i] = textureCatalog.Find( directory, name );
			}
			var materialKey = string.Join( "|", paths );
			if ( !materials.TryGetValue( materialKey, out var material ) )
			{
				material = new Material<ObjectUniformBuffer>( "content/shaders/test.shader" );
				material.Set( "Color", paths.Select( path => path == null
					? missingTexture ??= Texture.Missing : new Texture( path, TextureFlags.Repeat ) ).ToArray() );
				materials.Add( materialKey, material );
			}

			var vertices = new Vertex[mesh.Vertices.Length];
			for ( int i = 0; i < vertices.Length; i++ )
			{
				var p = System.Numerics.Vector3.Transform( mesh.Vertices[i].Position.GetSystemVector3(), world );
				var n = System.Numerics.Vector3.TransformNormal( mesh.Normals[i].GetSystemVector3(), world );
				int slot = (int)mesh.Vertices[i].TextureIndex;
				vertices[i] = new Vertex
				{
					Position = new Vector3( p.X, p.Z, p.Y ), Normal = new Vector3( n.X, n.Z, n.Y ).Normal,
					TexCoords = mesh.TexCoords[i], TexIndex = slot,
					MatFlags = mesh.Materials[slot].Flags | (opaqueBase && node == file.RootNodeIndex ? OpaqueMaterial : 0u)
				};
			}

			_ = new ModelEntity
			{
				// Bake static placement so shared materials use the same model uniform.
				Model = new Model( vertices, mesh.Indices, material ), Rotation = Quaternion.Identity
			};
		}
	}
}
