using Aardvark.Base;
using Aardvark.Data;
using Aardvark.Data.Points;
using Aardvark.Geometry.Points;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;

namespace Aardvark.Geometry.Tests
{
    [TestFixture]
    public class EmptyQueryAttributeTests
    {
        [Test]
        public void EmptyLeafAndLodFrontSelectionsDoNotInspectOptionalAttributes()
        {
            foreach (var front in new[] { false, true })
            foreach (var attributes in new[] { false, true })
            foreach (var parts in new[] { "none", "scalar", "int" })
            {
                using var f = new Fixture(32, front, attributes, parts, false);
                var node = DispatchProxy.Create<IPointCloudNode, AccessProbe>();
                var probe = (AccessProbe)(object)node;
                probe.Target = f.Node;
                var visited = new List<V3d>();
                var classifiers = new List<string>();
                var result = node.QueryPoints(_ => { classifiers.Add("inside"); return false; },
                    _ => { classifiers.Add("outside"); return false; }, p => { visited.Add(p); return false; }, f.Cutoff).ToArray();
                var context = $"front={front}, attributes={attributes}, parts={parts}";
                Assert.That(result, Is.Empty, context);
                Assert.That(visited, Is.EqualTo(f.Positions), context);
                Assert.That(classifiers, Is.EqualTo(new[] { "outside", "inside" }), context);
                Assert.That(probe.OptionalAccesses, Is.Empty, context);
            }
        }

        [Test]
        public void MatchingSelectionsKeepAllAttributesPartLabelsAndOwnership()
        {
            foreach (var front in new[] { false, true })
            foreach (var attributes in new[] { false, true })
            foreach (var parts in new[] { "none", "scalar", "byte", "short", "int" })
            foreach (var all in new[] { false, true })
            {
                using var f = new Fixture(32, front, attributes, parts, false);
                var node = DispatchProxy.Create<IPointCloudNode, AccessProbe>();
                var probe = (AccessProbe)(object)node;
                probe.Target = f.Node;
                var selected = Enumerable.Range(0, 32).Where(i => all || i % 3 == 1).ToArray();
                var calls = 0;
                var actual = node.QueryPoints(_ => false, _ => false,
                    _ => { var i = calls++; return all || i % 3 == 1; }, f.Cutoff).Single();
                Assert.That(calls, Is.EqualTo(32));
                var context = $"front={front}, attributes={attributes}, parts={parts}, all={all}";
                CheckChunk(actual, f, selected, context);
                Assert.That(probe.OptionalAccesses, Does.Contain("get_PartIndices"), context);
                ClearChunk(actual);
                CheckChunk(f.Node.QueryPoints(_ => false, _ => false,
                    p => selected.Contains(Array.IndexOf(f.Positions, p)), f.Cutoff).Single(), f, selected, context + ", after mutation");
                Assert.That(f.Node.PositionsAbsolute, Is.EqualTo(f.Positions), context);
            }
        }

        [Test]
        public void ResidentDescriptorsWithEvictedPayloadsAvoidEmptyQueryReads()
        {
            foreach (var front in new[] { false, true })
            {
                using var f = new Fixture(32, front, true, "int", true);
                var context = $"front={front}";
                // Decoding performs its own array-length checks. Those reads are setup, not query reads.
                Assert.That(f.DecodeReads, Does.Contain(f.Node.Id.ToString()), context);
                foreach (var key in f.AttributeKeys.Take(4)) Assert.That(f.DecodeReads, Does.Contain(key), context);
                foreach (var empty in new[] { true, false })
                {
                    f.EvictAttributes();
                    Assert.That(f.Storage.Cache.ContainsKey(f.Node.Id.ToString()), Is.True, context);
                    Assert.That(f.Node.Positions.TryGetFromCache(out _), Is.True, context);
                    var result = f.Node.QueryPoints(_ => false, _ => false, _ => !empty, f.Cutoff).ToArray();
                    Assert.That(f.Reads, Is.EquivalentTo(empty ? Array.Empty<string>() : f.AttributeKeys), $"{context}, empty={empty}");
                    Assert.That(f.Writes, Is.EqualTo(f.WritesAfterSetup), context);
                    if (empty) Assert.That(result, Is.Empty, context);
                    else CheckChunk(result.Single(), f, Enumerable.Range(0, 32).ToArray(), context);
                }
            }
        }

        [Test]
        public void ClassifiersCutoffsFullyInsideAndTraversalKeepTheirContracts()
        {
            foreach (var front in new[] { false, true })
            {
                using var f = new Fixture(32, front, true, "scalar", true);
                bool UnexpectedNode(IPointCloudNode _) => throw new AssertionException("Unexpected node classifier.");
                bool UnexpectedPosition(V3d _) => throw new AssertionException("Unexpected point predicate.");
                Assert.That(f.Node.QueryPoints(UnexpectedNode, UnexpectedNode, UnexpectedPosition, f.Node.Cell.Exponent + 1), Is.Empty);
                Assert.That(f.Node.QueryPoints(UnexpectedNode, _ => true, UnexpectedPosition, f.Cutoff), Is.Empty);
                var all = f.Node.QueryPoints(_ => true, _ => false, UnexpectedPosition, f.Cutoff).Single();
                CheckChunk(all, f, Enumerable.Range(0, 32).ToArray(), "fully inside");
                ClearChunk(all);
                CheckChunk(f.Node.QueryPoints(_ => true, _ => false, UnexpectedPosition, f.Cutoff).Single(),
                    f, Enumerable.Range(0, 32).ToArray(), "fully inside owns arrays");
                // Without a LoD cutoff, the real child descriptor is traversed instead of the front sample.
                CheckChunk(f.Node.QueryPoints(_ => false, _ => false, _ => true).Single(),
                    f, Enumerable.Range(0, 32).ToArray(), "full-resolution traversal");
            }
        }

        private static void CheckChunk(Chunk actual, Fixture f, int[] selected, string context)
        {
            Assert.That(actual.Count, Is.EqualTo(selected.Length), context);
            Assert.That(actual.Positions, Is.EqualTo(selected.Select(i => f.Positions[i])), context);
            Assert.That(actual.Colors, f.HasAttributes ? Is.EqualTo(selected.Select(i => f.Colors[i])) : Is.Null, context);
            Assert.That(actual.Normals, f.HasAttributes ? Is.EqualTo(selected.Select(i => f.Normals[i])) : Is.Null, context);
            Assert.That(actual.Intensities, f.HasAttributes ? Is.EqualTo(selected.Select(i => f.Intensities[i])) : Is.Null, context);
            Assert.That(actual.Classifications, f.HasAttributes ? Is.EqualTo(selected.Select(i => f.Classifications[i])) : Is.Null, context);
            Assert.That(actual.TryGetPartIndices(), f.Labels == null ? Is.Null : Is.EqualTo(selected.Select(i => f.Labels[i])), context);
            if (f.PartKind == "scalar") Assert.That(actual.PartIndices, Is.EqualTo(17), context);
            else if (f.PartKind != "none")
                Assert.That(actual.PartIndices.GetType(), Is.EqualTo(f.PartKind == "byte" ? typeof(byte[]) : f.PartKind == "short" ? typeof(short[]) : typeof(int[])), context);
        }

        private static void ClearChunk(Chunk chunk)
        {
            foreach (var array in new object[] { chunk.Positions, chunk.Colors, chunk.Normals, chunk.Intensities, chunk.Classifications, chunk.PartIndices })
                if (array is Array a) Array.Clear(a, 0, a.Length);
        }

        // The interface is large; a test-local forwarding proxy avoids a second node implementation.
        public class AccessProbe : DispatchProxy
        {
            public IPointCloudNode Target;
            public readonly List<string> OptionalAccesses = new List<string>();
            protected override object Invoke(MethodInfo method, object[] args)
            {
                if (new[] { "get_HasColors", "get_Colors", "get_HasNormals", "get_Normals", "get_HasIntensities", "get_Intensities",
                    "get_HasClassifications", "get_Classifications", "get_HasPartIndices", "get_PartIndices" }.Contains(method.Name))
                {
                    OptionalAccesses.Add(method.Name);
                }
                return method.Invoke(Target, args);
            }
        }

        private sealed class Fixture : IDisposable
        {
            public readonly Storage Storage;
            public readonly IPointCloudNode Node;
            public readonly int Cutoff;
            public readonly V3d[] Positions;
            public readonly C4b[] Colors;
            public readonly V3f[] Normals;
            public readonly int[] Intensities;
            public readonly byte[] Classifications;
            public readonly int[] Labels;
            public readonly string PartKind;
            public readonly bool HasAttributes;
            public readonly List<string> AttributeKeys = new List<string>();
            public readonly List<string> Reads = new List<string>();
            public readonly string[] DecodeReads;
            public int Writes;
            public readonly int WritesAfterSetup;

            public Fixture(int count, bool front, bool attributes, string partKind, bool external)
            {
                HasAttributes = attributes; PartKind = partKind;
                var bytes = new Dictionary<string, byte[]>();
                Storage = new Storage((key, _, create) => { Writes++; bytes[key] = create(); },
                    key => { Reads.Add(key); return bytes.TryGetValue(key, out var value) ? value : null; },
                    (key, offset, length) => bytes[key].Skip((int)offset).Take(length).ToArray(),
                    key => bytes.Remove(key), () => { }, () => { }, new LruDictionary<string, object>(1L << 26));
                Positions = Enumerable.Range(0, count).Select(i => new V3d(0.5 + i / (2.0 * count), 0.5, 0.5)).ToArray();
                Colors = Enumerable.Range(0, count).Select(i => new C4b((byte)i, (byte)(i + 1), (byte)(i + 2), (byte)(255 - i % 256))).ToArray();
                Normals = Enumerable.Range(0, count).Select(i => new V3f(i, -i, i + 1)).ToArray();
                Intensities = Enumerable.Range(0, count).Select(i => i * 7 - 20).ToArray();
                Classifications = Enumerable.Range(0, count).Select(i => (byte)(i % 251)).ToArray();
                Labels = partKind == "none" ? null : Enumerable.Range(0, count).Select(i => partKind == "scalar" ? 17 : (partKind == "byte" ? 4 : partKind == "short" ? 300 : 1000) + i % 3).ToArray();
                var shared = ImmutableDictionary<Durable.Def, object>.Empty;
                void Attribute(Durable.Def inline, Durable.Def reference, Array values)
                {
                    if (!external) { shared = shared.Add(inline, values); return; }
                    var id = Guid.NewGuid(); Storage.Add(id, values); AttributeKeys.Add(id.ToString());
                    shared = shared.Add(reference, id);
                }
                if (attributes)
                {
                    Attribute(Durable.Octree.Colors4b, Durable.Octree.Colors4bReference, Colors);
                    Attribute(Durable.Octree.Normals3f, Durable.Octree.Normals3fReference, Normals);
                    Attribute(Durable.Octree.Intensities1i, Durable.Octree.Intensities1iReference, Intensities);
                    Attribute(Durable.Octree.Classifications1b, Durable.Octree.Classifications1bReference, Classifications);
                }
                if (partKind == "scalar") shared = shared.Add(Durable.Octree.PerCellPartIndex1i, 17);
                else if (partKind == "byte") Attribute(Durable.Octree.PerPointPartIndex1b, Durable.Octree.PerPointPartIndex1bReference, Labels.Select(x => (byte)x).ToArray());
                else if (partKind == "short") Attribute(Durable.Octree.PerPointPartIndex1s, Durable.Octree.PerPointPartIndex1sReference, Labels.Select(x => (short)x).ToArray());
                else if (partKind == "int") Attribute(Durable.Octree.PerPointPartIndex1i, Durable.Octree.PerPointPartIndex1iReference, Labels);
                if (Labels != null) shared = shared.Add(Durable.Octree.PartIndexRange, new Range1i(Labels.Min(), Labels.Max()));
                Guid StoreNode(Cell cell, Guid? child)
                {
                    var id = Guid.NewGuid();
                    var local = Positions.Select(p => (V3f)(p - cell.GetCenter())).ToArray();
                    var psId = Guid.NewGuid(); Storage.Add(psId, local);
                    var data = shared.Add(Durable.Octree.NodeId, id).Add(Durable.Octree.Cell, cell)
                        .Add(Durable.Octree.PointCountCell, count).Add(Durable.Octree.PointCountTreeLeafs, (long)count)
                        .Add(Durable.Octree.PositionsLocal3fReference, psId)
                        .Add(Durable.Octree.BoundingBoxExactLocal, new Box3f(local))
                        .Add(Durable.Octree.BoundingBoxExactGlobal, new Box3d(Positions))
                        .Add(Durable.Octree.MinTreeDepth, child.HasValue ? 1 : 0).Add(Durable.Octree.MaxTreeDepth, child.HasValue ? 1 : 0);
                    if (child.HasValue) data = data.Add(Durable.Octree.SubnodesGuids, new[] { child.Value, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty, Guid.Empty });
                    Storage.Add(id.ToString(), Aardvark.Data.Codec.Serialize(Durable.Octree.Node, data));
                    return id;
                }
                var leaf = StoreNode(new Cell(0, 0, 0, 1), null);
                var root = front ? StoreNode(new Cell(0, 0, 0, 2), leaf) : leaf;
                Storage.Cache.Clear(); Reads.Clear();
                Node = Storage.GetPointCloudNode(root);
                DecodeReads = Reads.ToArray(); WritesAfterSetup = Writes;
                Cutoff = front ? Node.Cell.Exponent : int.MinValue;
                Reads.Clear();
            }
            public void EvictAttributes()
            {
                foreach (var key in AttributeKeys) Storage.Cache.Remove(key);
                Reads.Clear();
            }
            public void Dispose() => Storage.Dispose();
        }
    }
}
