using Aardvark.Base;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aardvark.Geometry.Tests
{
    [TestFixture]
    public class KdFlatBoxQueryTests
    {
        private static Box3d Slab(int axis, double min, double max, double radius = 2)
        {
            var lo = new V3d(-radius);
            var hi = new V3d(radius);
            lo[axis] = min;
            hi[axis] = max;
            return new Box3d(lo, hi);
        }

        private static int[] Candidates(KdIntersectionTree tree, Box3d box)
        {
            static IEnumerable<int> Slice(int[] indices, int first, int count) =>
                new ArraySegment<int>(indices, first, count);
            return tree.NodesIntersectingBox(box)?.Indices(Slice, Slice).ToArray() ?? Array.Empty<int>();
        }

        [Test]
        public void PartialSelectionsMatchDirectChecksBeforeAndAfterFlattening() => CheckQueries(false);

        [Test]
        public void FullDisjointAndBorderOnlySelectionsKeepTheirScope() => CheckQueries(true);

        private static void CheckQueries(bool controls)
        {
            for (int axis = 0; axis < 3; axis++)
            foreach (var n in new[] { 32, 64, 128, 256, 512, 1024 })
            {
                var boxes = Enumerable.Range(0, n).Select(i => Slab(axis, 4 * i, 4 * i + 1, 1)).ToArray();
                var original = (Box3d[])boxes.Clone();
                var set = new IntersectableBoxSet(boxes);
                var tree = new KdIntersectionTree(set,
                    KdIntersectionTree.BuildFlags.Raytracing | KdIntersectionTree.BuildFlags.NoMultithreading);
                var context = $"axis={axis}, n={n}";
                Assert.That(tree.Tree.Leafs().Count(), Is.GreaterThan(2), context);

                // The boxes are in traversal order and none straddle a split.
                var ranges = controls
                    ? new[] { (-1.0, 4.0 * n), (-10.0, -2.0), (0.25, 0.75) }
                    : new[] { (-1.0, n + 0.5), (3 * n + 0.5, 4.0 * n), (n + 0.5, 3 * n + 0.5) };
                var queries = ranges.Select(r => Slab(axis, r.Item1, r.Item2)).ToArray();
                var candidates = queries.Select(q => Candidates(tree, q)).ToArray();
                foreach (var flat in new[] { false, true })
                {
                    if (flat) tree.Flatten();
                    Assert.That(tree.Tree is KdFlat, Is.EqualTo(flat), context);
                    for (int i = 0; i < queries.Length; i++)
                    {
                        var box = queries[i];
                        var label = $"{context}, range={ranges[i]}, flat={flat}";
                        var indices = Enumerable.Range(0, n);
                        Assert.That(tree.ObjectsIntersectingBox(box).ToArray(),
                            Is.EqualTo(indices.Where(id => set.ObjectIntersectsBox(id, box))), label);
                        Assert.That(tree.ObjectsInsideBox(box).ToArray(),
                            Is.EqualTo(indices.Where(id => set.ObjectIsInsideBox(id, box))), label);
                        if (flat) Assert.That(Candidates(tree, box), Is.EqualTo(candidates[i]), label);
                    }
                }
                Assert.That(boxes, Is.EqualTo(original), context);
            }
        }

        [Test]
        public void CoveredSubtreesAndLeavesUseTheirOwnSlicesAndKeepSplitDuplicates()
        {
            for (int axis = 0; axis < 3; axis++)
            {
                // Root at slot 1 splits at 0. Its left subtree splits at -4.
                // Object 2 spans the root split and occurs in both adjacent leaves.
                var set = new IntersectableBoxSet(Slab(axis, -6.5, -6, 1), Slab(axis, -3.5, -3, 1),
                    Slab(axis, -1, 1, 1), Slab(axis, 5, 6, 1), Slab(axis, -8, -7.5, 1), Slab(axis, -2, -1.5, 1));
                var code = (short)(axis - 3);
                var splits = new[] { -4.0, 0.0 };
                var nodes = new[] { 2 | (3 << 16), 8, 4, (ushort)code | (2 << 16), 0, 1 };
                var indices = new[] { -1, 3, 2, -1, 2, 1, 5, -1, 4, 0, -1 };
                var original = (Splits: splits.ToArray(), Nodes: nodes.ToArray(), Indices: indices.ToArray());
                var tree = new KdIntersectionTree
                {
                    ObjectSet = set, BoundingBox3d = Slab(axis, -9, 7, 1),
                    Tree = new KdFlat(code, 1, splits, nodes, indices)
                };

                void Check(double min, double max, params (bool Interior, int First, int Count)[] expected)
                {
                    var box = Slab(axis, min, max);
                    var context = $"axis={axis}, range=[{min}, {max}]";
                    var slices = new List<(bool, int, int)>();
                    IEnumerable<int> Select(bool interior, int[] array, int first, int count)
                    {
                        Assert.That(array, Is.SameAs(indices), context);
                        slices.Add((interior, first, count));
                        for (int i = first; i < first + count; i++) yield return array[i];
                    }
                    var candidates = tree.NodesIntersectingBox(box).Indices(
                        (a, f, c) => Select(true, a, f, c), (a, f, c) => Select(false, a, f, c)).ToArray();
                    Assert.That(slices, Is.EqualTo(expected), context);
                    var ordered = expected.SelectMany(s => new ArraySegment<int>(original.Indices, s.First, s.Count)).ToArray();
                    Assert.That(candidates, Is.EqualTo(ordered), context);
                    Assert.That(tree.ObjectsIntersectingBox(box).ToArray(),
                        Is.EqualTo(ordered.Where(id => set.ObjectIntersectsBox(id, box))), context);
                    Assert.That(tree.ObjectsInsideBox(box).ToArray(),
                        Is.EqualTo(ordered.Where(id => set.ObjectIsInsideBox(id, box))), context);
                }

                Check(-10, 10, (true, 8, 2), (true, 4, 3), (true, 1, 2));
                Check(-10, 0.5, (true, 8, 2), (true, 4, 3), (false, 1, 2));
                Check(-0.5, 10, (false, 4, 3), (true, 1, 2));
                Check(-5, 1.5, (false, 8, 2), (true, 4, 3), (false, 1, 2));
                Check(-10, -3.25, (true, 8, 2), (false, 4, 3));
                Assert.That(splits, Is.EqualTo(original.Splits), $"axis={axis}");
                Assert.That(nodes, Is.EqualTo(original.Nodes), $"axis={axis}");
                Assert.That(indices, Is.EqualTo(original.Indices), $"axis={axis}");
            }
        }
    }
}
