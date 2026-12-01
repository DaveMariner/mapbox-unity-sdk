using System;
using Unity.Collections;

namespace Mapbox.UnityMapService
{
	/// <summary>Flags naming the four raster edges, in the array's bottom-up orientation.</summary>
	[Flags]
	public enum TerrainEdges
	{
		None = 0,
		South = 1, // array row 0 (textures are bottom-up: PNG row 255)
		North = 2, // array row height - 1
		West = 4,  // array column 0
		East = 8,  // array column width - 1
	}

	/// <summary>
	/// Reconciles a known Mapbox Terrain-RGB payload artifact: an edge row or column
	/// of the served PNG where all 256 pixels encode exactly sea level while the
	/// terrain continues inland (observed on tile 14/4822/6143, south edge; may occur
	/// on any edge). Left alone, the bad row reaches the CPU terrain mesh as a chasm.
	///
	/// The reconciliation is byte-exact and self-contained per tile: an edge qualifies
	/// only if every one of its pixels is the exact sea-level code, and it is then
	/// replaced verbatim with the adjacent interior row/column. No thresholds on
	/// elevation magnitude are involved, and neighboring tiles are never consulted,
	/// so the result is deterministic under any tile load order. A raster that is
	/// entirely sea level (flat water) passes through untouched.
	///
	/// Runs on the RGBA byte buffer after PNG decode and before the elevation decode
	/// jobs, so cached payloads on disk stay pristine and the jobs' in-pass min/max
	/// are computed over corrected data.
	///
	/// Channel layout: both decode paths (<see cref="SyncExtractElevationArray"/>,
	/// <see cref="AsyncExtractElevationArray"/>) read the terrain-rgb channels from
	/// bytes +1/+2/+3 of each 4-byte pixel (byte +0 is unused by the decode).
	///
	/// This helper MUTATES the source buffer. That is safe for terrain-rgb rasters,
	/// which are data textures and never rendered.
	///
	/// PRIME SUSPECT: if a dataset ever turns out to legitimately contain all-sea-level
	/// edge rows (a valid 100000-code boundary line in a served PNG), this
	/// reconciliation is the first suspect for any "odd" boundary rendering artifact.
	/// The remedy in that case is to relocate the fix further down the chain
	/// (post-decode, conditioned on a real anomaly, optionally neighbor-aware) rather
	/// than to loosen the byte-exact rule here.
	/// </summary>
	internal static class TerrainEdgeReconciler
	{
		/// <summary>Encoded Terrain-RGB value for exactly 0 m: -10000 + 100000 * 0.1.</summary>
		public const int SeaLevelCode = 100000;

		private const byte SeaLevelR = 1;   // 100000 = 1 * 65536
		private const byte SeaLevelG = 134; //         + 134 * 256
		private const byte SeaLevelB = 160; //         + 160

		private const int BytesPerPixel = 4;
		private const int ROffset = 1;
		private const int GOffset = 2;
		private const int BOffset = 3;

		/// <summary>
		/// Detects and patches fully-sea-level edge rows/columns in place.
		/// Returns the set of reconciled edges, or <see cref="TerrainEdges.None"/> when the
		/// buffer was left unchanged (healthy edges, mixed coastal edge rows, or an
		/// entirely sea-level raster).
		/// </summary>
		public static TerrainEdges ReconcileEdges(NativeArray<byte> pixels, int width)
		{
			var height = width;
			if (width < 3 || pixels.Length != (long)width * height * 4)
			{
				return TerrainEdges.None;
			}

			long totalSea = 0;
			var southSea = 0;
			var northSea = 0;
			var westSea = 0;
			var eastSea = 0;
			for (var y = 0; y < height; y++)
			{
				for (var x = 0; x < width; x++)
				{
					var i = (y * width + x) * BytesPerPixel;
					if (pixels[i + ROffset] != SeaLevelR || pixels[i + GOffset] != SeaLevelG || pixels[i + BOffset] != SeaLevelB)
					{
						continue;
					}

					totalSea++;
					if (y == 0) southSea++;
					else if (y == height - 1) northSea++;
					if (x == 0) westSea++;
					else if (x == width - 1) eastSea++;
				}
			}

			// A raster that is entirely sea level is legitimately flat water (or wholly
			// absent data) — pass it through untouched.
			if (totalSea == (long)width * height)
			{
				return TerrainEdges.None;
			}

			var edges = TerrainEdges.None;
			if (southSea == width) edges |= TerrainEdges.South;
			if (northSea == width) edges |= TerrainEdges.North;
			if (westSea == height) edges |= TerrainEdges.West;
			if (eastSea == height) edges |= TerrainEdges.East;
			if (edges == TerrainEdges.None)
			{
				return TerrainEdges.None;
			}

			// Verbatim substitution from the adjacent interior row/column. Sources are
			// interior samples and never overlap each other, so patch order is free.
			if ((edges & TerrainEdges.South) != 0) CopyRow(pixels, width, 1, 0);
			if ((edges & TerrainEdges.North) != 0) CopyRow(pixels, width, height - 2, height - 1);
			if ((edges & TerrainEdges.West) != 0) CopyColumn(pixels, width, 1, 0);
			if ((edges & TerrainEdges.East) != 0) CopyColumn(pixels, width, width - 2, width - 1);

			// Corners shared by an adjacent flagged pair take the diagonal interior
			// pixel. The diagonal (x±1, y±1) is a genuine interior sample even when all
			// four edges are flagged, and a legitimately sea-level diagonal is honored
			// as-is (interior sea level is valid terrain).
			if ((edges & TerrainEdges.South) != 0 && (edges & TerrainEdges.West) != 0) CopyPixel(pixels, width, 1, 1, 0, 0);
			if ((edges & TerrainEdges.South) != 0 && (edges & TerrainEdges.East) != 0) CopyPixel(pixels, width, width - 2, 1, width - 1, 0);
			if ((edges & TerrainEdges.North) != 0 && (edges & TerrainEdges.West) != 0) CopyPixel(pixels, width, 1, height - 2, 0, height - 1);
			if ((edges & TerrainEdges.North) != 0 && (edges & TerrainEdges.East) != 0) CopyPixel(pixels, width, width - 2, height - 2, width - 1, height - 1);

			return edges;
		}

		private static void CopyRow(NativeArray<byte> pixels, int width, int sourceY, int targetY)
		{
			var source = sourceY * width * BytesPerPixel;
			var target = targetY * width * BytesPerPixel;
			for (var i = 0; i < width * BytesPerPixel; i++)
			{
				pixels[target + i] = pixels[source + i];
			}
		}

		private static void CopyColumn(NativeArray<byte> pixels, int width, int sourceX, int targetX)
		{
			var height = width;
			for (var y = 0; y < height; y++)
			{
				CopyPixel(pixels, width, sourceX, y, targetX, y);
			}
		}

		private static void CopyPixel(NativeArray<byte> pixels, int width, int sourceX, int sourceY, int targetX, int targetY)
		{
			var source = (sourceY * width + sourceX) * BytesPerPixel;
			var target = (targetY * width + targetX) * BytesPerPixel;
			for (var i = 0; i < BytesPerPixel; i++)
			{
				pixels[target + i] = pixels[source + i];
			}
		}
	}
}
