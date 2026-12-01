using System;
using Mapbox.UnityMapService;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace Mapbox.BaseModuleTests
{
	/// <summary>
	/// Regression coverage for the Mapbox Terrain-RGB fully-sea-level edge row
	/// artifact (see TerrainEdgeReconciler). Detection is byte-exact, direction
	/// symmetric, magnitude independent, and self-contained per tile.
	/// </summary>
	public class TerrainEdgeReconcilerTests
	{
		private const int Width = 16;

		[Test]
		public void FullySeaLevelEdgeIsReconciledFromAdjacentInterior(
			[Values(
				TerrainEdges.South,
				TerrainEdges.North,
				TerrainEdges.West,
				TerrainEdges.East)]
			TerrainEdges edge)
		{
			using (var raster = MakeRaster(Width))
			{
				PlantSeaLevelEdge(raster, Width, edge);

				var result = TerrainEdgeReconciler.ReconcileEdges(raster, Width);

				Assert.AreEqual(edge, result);
				for (var i = 0; i < Width; i++)
				{
					switch (edge)
					{
						case TerrainEdges.South:
							Assert.AreEqual(CodeOf(raster, Width, i, 1), CodeOf(raster, Width, i, 0), $"column {i}");
							break;
						case TerrainEdges.North:
							Assert.AreEqual(CodeOf(raster, Width, i, Width - 2), CodeOf(raster, Width, i, Width - 1), $"column {i}");
							break;
						case TerrainEdges.West:
							Assert.AreEqual(CodeOf(raster, Width, 1, i), CodeOf(raster, Width, 0, i), $"row {i}");
							break;
						case TerrainEdges.East:
							Assert.AreEqual(CodeOf(raster, Width, Width - 2, i), CodeOf(raster, Width, Width - 1, i), $"row {i}");
							break;
						default:
							Assert.Fail("unexpected edge");
							break;
					}
				}
			}
		}

		[Test]
		public void HealthyEdgesAreUntouched()
		{
			using (var raster = MakeRaster(Width))
			using (var snapshot = Snapshot(raster))
			{
				var result = TerrainEdgeReconciler.ReconcileEdges(raster, Width);

				Assert.AreEqual(TerrainEdges.None, result);
				AssertSamePixels(snapshot, raster, Width, "healthy raster");
			}
		}

		[Test]
		public void MixedSeaAndLandEdgeRowIsNotFlagged()
		{
			// A real coastal edge: half the row is sea level, half is land. Must not
			// qualify — only 256-for-256 exact sea-level edges are artifacts.
			using (var raster = MakeRaster(Width))
			{
				for (var x = 0; x < Width / 2; x++)
				{
					SetHeight(raster, Width, x, 0, 0f); // sea level
				}

				var result = TerrainEdgeReconciler.ReconcileEdges(raster, Width);

				Assert.AreEqual(TerrainEdges.None, result);
				Assert.AreEqual(TerrainEdgeReconciler.SeaLevelCode, CodeOf(raster, Width, 0, 0), "sea pixel kept");
				Assert.AreNotEqual(TerrainEdgeReconciler.SeaLevelCode, CodeOf(raster, Width, Width / 2, 0), "land pixel kept");
			}
		}

		[Test]
		public void EdgeQualificationIsIndependentOfElevationMagnitude()
		{
			// Whether the inland terrain sits at 6-8 m or 150 m+ must make no
			// difference: healthy edges stay untouched in both cases.
			foreach (var inland in new[] { 7.3, 150.0, 240.0 })
			{
				using (var raster = MakeRaster(Width, inland))
				{
					var result = TerrainEdgeReconciler.ReconcileEdges(raster, Width);

					Assert.AreEqual(TerrainEdges.None, result, $"inland {inland} m");
				}
			}
		}

		[Test]
		public void AdjacentFlaggedPairSetsSharedCornerFromDiagonalInterior()
		{
			using (var raster = MakeRaster(Width))
			{
				PlantSeaLevelRow(raster, Width, 0); // south
				PlantSeaLevelColumn(raster, Width, 0); // west

				var result = TerrainEdgeReconciler.ReconcileEdges(raster, Width);

				Assert.AreEqual(TerrainEdges.South | TerrainEdges.West, result);
				Assert.AreEqual(CodeOf(raster, Width, 1, 1), CodeOf(raster, Width, 0, 0), "SW corner from diagonal interior");
				Assert.AreNotEqual(TerrainEdgeReconciler.SeaLevelCode, CodeOf(raster, Width, Width - 1, 0), "SE corner untouched");
				Assert.AreNotEqual(TerrainEdgeReconciler.SeaLevelCode, CodeOf(raster, Width, 0, Width - 1), "NW corner untouched");
				for (var x = 1; x < Width; x++)
				{
					Assert.AreEqual(CodeOf(raster, Width, x, 1), CodeOf(raster, Width, x, 0), $"south row, column {x}");
				}

				for (var y = 1; y < Width; y++)
				{
					Assert.AreEqual(CodeOf(raster, Width, 1, y), CodeOf(raster, Width, 0, y), $"west column, row {y}");
				}
			}
		}

		[Test]
		public void AllFourFlaggedEdgesPatchAndCornersUseDiagonals()
		{
			using (var raster = MakeRaster(Width))
			{
				PlantSeaLevelRow(raster, Width, 0);
				PlantSeaLevelRow(raster, Width, Width - 1);
				PlantSeaLevelColumn(raster, Width, 0);
				PlantSeaLevelColumn(raster, Width, Width - 1);

				var result = TerrainEdgeReconciler.ReconcileEdges(raster, Width);

				Assert.AreEqual(
					TerrainEdges.South | TerrainEdges.North
					| TerrainEdges.West | TerrainEdges.East, result);
				Assert.AreEqual(CodeOf(raster, Width, 1, 1), CodeOf(raster, Width, 0, 0), "SW corner");
				Assert.AreEqual(CodeOf(raster, Width, Width - 2, 1), CodeOf(raster, Width, Width - 1, 0), "SE corner");
				Assert.AreEqual(CodeOf(raster, Width, 1, Width - 2), CodeOf(raster, Width, 0, Width - 1), "NW corner");
				Assert.AreEqual(CodeOf(raster, Width, Width - 2, Width - 2), CodeOf(raster, Width, Width - 1, Width - 1), "NE corner");
				for (var i = 0; i < Width; i++)
				{
					Assert.AreEqual(CodeOf(raster, Width, i, 1), CodeOf(raster, Width, i, 0), $"south row, column {i}");
					Assert.AreEqual(CodeOf(raster, Width, i, Width - 2), CodeOf(raster, Width, i, Width - 1), $"north row, column {i}");
					Assert.AreEqual(CodeOf(raster, Width, 1, i), CodeOf(raster, Width, 0, i), $"west column, row {i}");
					Assert.AreEqual(CodeOf(raster, Width, Width - 2, i), CodeOf(raster, Width, Width - 1, i), $"east column, row {i}");
				}
			}
		}

		[Test]
		public void EntirelySeaLevelRasterIsUntouched()
		{
			using (var raster = MakeRaster(Width))
			using (var snapshot = Snapshot(raster))
			{
				for (var y = 0; y < Width; y++)
				{
					PlantSeaLevelRow(raster, Width, y);
				}

				var result = TerrainEdgeReconciler.ReconcileEdges(raster, Width);

				Assert.AreEqual(TerrainEdges.None, result);
				AssertSamePixels(snapshot, raster, Width, "ocean raster");
			}
		}

		[Test]
		public void LegitimateInteriorSeaLevelIsHonoredIncludingAsCornerDiagonal()
		{
			using (var raster = MakeRaster(Width))
			{
				PlantSeaLevelRow(raster, Width, 0); // south
				PlantSeaLevelColumn(raster, Width, 0); // west
				SetHeight(raster, Width, 1, 1, 0f); // the SW corner diagonal is real water

				var result = TerrainEdgeReconciler.ReconcileEdges(raster, Width);

				Assert.AreEqual(TerrainEdges.South | TerrainEdges.West, result);
				Assert.AreEqual(TerrainEdgeReconciler.SeaLevelCode, CodeOf(raster, Width, 1, 1), "interior sea level kept");
				Assert.AreEqual(TerrainEdgeReconciler.SeaLevelCode, CodeOf(raster, Width, 0, 0), "corner honors its diagonal");
			}
		}

		[Test]
		public void SyncDecodeProducesReconciledHeights()
		{
			// End-to-end through the sync decode path: texture bytes carry the
			// terrain-rgb channels at +1/+2/+3 (the pipeline's historical swizzle),
			// the south edge is the artifact row, and the decoded heights must show
			// it reconciled from the adjacent interior row. Min/max are computed by
			// the job in the same pass over already-patched bytes and are not
			// surfaced by this overload.
			var texture = new Texture2D(Width, Width, TextureFormat.RGBA32, false, true);
			float[] heights = null;
			try
			{
				var colors = new Color32[Width * Width];
				for (var y = 0; y < Width; y++)
				{
					for (var x = 0; x < Width; x++)
					{
						var code = EncodeCode(42.5 + 0.25 * x + 1.5 * y);
						if (y == 0) code = TerrainEdgeReconciler.SeaLevelCode;
						colors[y * Width + x] = new Color32(0, (byte)((code >> 16) & 255), (byte)((code >> 8) & 255), (byte)(code & 255));
					}
				}

				texture.SetPixels32(colors);
				texture.Apply(false, false);

				new SyncExtractElevationArray().ExtractHeightData(texture, h => heights = h);

				Assert.IsNotNull(heights);
				Assert.AreEqual(Width * Width, heights.Length);
				for (var x = 0; x < Width; x++)
				{
					var reconciledFrom = DecodeHeightFromCode(EncodeCode(42.5 + 0.25 * x + 1.5 * 1));
					var actual = heights[0 * Width + x];
					Assert.AreEqual((double)reconciledFrom, (double)actual, 0.001, $"south row, column {x}");
					Assert.That(actual, Is.Not.EqualTo(0).Within(0.001), "artifact zero must not survive decode");
				}
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(texture);
			}
		}

		// --- helpers ---

		/// <summary>Builds a raster with a distinct non-zero height at every pixel.</summary>
		private static NativeArray<byte> MakeRaster(int width, double baseHeight = 42.5)
		{
			var raster = new NativeArray<byte>(width * width * 4, Allocator.Persistent, NativeArrayOptions.ClearMemory);
			for (var y = 0; y < width; y++)
			{
				for (var x = 0; x < width; x++)
				{
					SetHeight(raster, width, x, y, baseHeight + 0.25 * x + 1.5 * y);
				}
			}

			return raster;
		}

		private static NativeArray<byte> Snapshot(NativeArray<byte> raster)
		{
			return new NativeArray<byte>(raster.ToArray(), Allocator.Persistent);
		}

		private static void PlantSeaLevelEdge(NativeArray<byte> raster, int width, TerrainEdges edge)
		{
			switch (edge)
			{
				case TerrainEdges.South: PlantSeaLevelRow(raster, width, 0); break;
				case TerrainEdges.North: PlantSeaLevelRow(raster, width, width - 1); break;
				case TerrainEdges.West: PlantSeaLevelColumn(raster, width, 0); break;
				case TerrainEdges.East: PlantSeaLevelColumn(raster, width, width - 1); break;
				default: Assert.Fail("unexpected edge"); break;
			}
		}

		private static void PlantSeaLevelRow(NativeArray<byte> raster, int width, int y)
		{
			for (var x = 0; x < width; x++)
			{
				SetHeight(raster, width, x, y, 0f);
			}
		}

		private static void PlantSeaLevelColumn(NativeArray<byte> raster, int width, int x)
		{
			for (var y = 0; y < width; y++)
			{
				SetHeight(raster, width, x, y, 0f);
			}
		}

		/// <summary>
		/// Writes a height in meters using the Terrain-RGB encoding, into the same
		/// byte slots (+1/+2/+3) the decode jobs read.
		/// </summary>
		private static void SetHeight(NativeArray<byte> raster, int width, int x, int y, double meters)
		{
			SetCode(raster, width, x, y, EncodeCode(meters));
		}

		private static void SetCode(NativeArray<byte> raster, int width, int x, int y, int code)
		{
			var i = (y * width + x) * 4;
			raster[i] = 0; // unused slot
			raster[i + 1] = (byte)((code >> 16) & 255);
			raster[i + 2] = (byte)((code >> 8) & 255);
			raster[i + 3] = (byte)(code & 255);
		}

		private static int EncodeCode(double meters)
		{
			return (int)Math.Round((meters + 10000.0) * 10.0);
		}

		private static int CodeOf(NativeArray<byte> raster, int width, int x, int y)
		{
			var i = (y * width + x) * 4;
			return (raster[i + 1] << 16) | (raster[i + 2] << 8) | raster[i + 3];
		}

		private static float DecodeHeightFromCode(int code)
		{
			return -10000f + code * 0.1f;
		}

		private static void AssertSamePixels(NativeArray<byte> expected, NativeArray<byte> actual, int width, string context)
		{
			for (var y = 0; y < width; y++)
			{
				for (var x = 0; x < width; x++)
				{
					Assert.AreEqual(CodeOf(expected, width, x, y), CodeOf(actual, width, x, y),
						$"{context}: pixel ({x},{y}) must be unchanged");
				}
			}
		}
	}
}
