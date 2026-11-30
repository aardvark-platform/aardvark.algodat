/*
    Copyright (C) 2006-2023. Aardvark Platform Team. http://github.com/aardvark-platform.
    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU Affero General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.
    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU Affero General Public License for more details.
    You should have received a copy of the GNU Affero General Public License
    along with this program.  If not, see <http://www.gnu.org/licenses/>.
*/
using LASzip.Net;
using NUnit.Framework;
using System;
using System.IO;

namespace Aardvark.Geometry.Tests
{
    /// <summary>
    /// LAS 1.4 point format 8 (RGB and NIR) in LASzip's layered compression (compressor 3, items POINT14 v3 and
    /// RGBNIR14 v3), whose RGB layer is larger than its NIR layer and whose NIR layer is not empty:
    /// TestData/pf8-layered.laz, 5000 points written by TestData/make_pf8.py (laspy with lazrs).
    /// </summary>
    [TestFixture]
    public class LasZipLayeredTests
    {
        const int Count = 5000;

        // What make_pf8.py writes for point i: red, green, blue, NIR.
        static ushort[] Written(int i) => new[]
        {
            (ushort)((long)i * 2654435761 % 65536), (ushort)(i * 40503 % 65536), (ushort)(i * 97 % 65536), (ushort)(1000 + i / 50)
        };

        [Test]
        public void PointFormat8LayeredReadsBackItsRgbAndNir()
        {
            var reader = new laszip();
            using var stream = File.OpenRead(Path.Combine(Config.TestDataDir, "pf8-layered.laz"));
            Assert.That(reader.open_reader_stream(stream, out var compressed, true), Is.EqualTo(0), reader.get_error());
            try
            {
                Assert.That(compressed, Is.True);
                Assert.That(reader.header.point_data_format, Is.EqualTo(8));
                Assert.That(reader.header.extended_number_of_point_records, Is.EqualTo((ulong)Count));
                for (var i = 0; i < Count; i++)
                {
                    Assert.That(reader.read_point(), Is.EqualTo(0), () => $"point {i}: {reader.get_error()}");
                    Assert.That(reader.point.rgb, Is.EqualTo(Written(i)), () => $"point {i}'s red, green, blue and NIR");
                }
            }
            finally
            {
                reader.close_reader();
            }
        }

        [Test]
        public void ACorruptChunkSaysWhatWentWrong()
        {
            var bytes = File.ReadAllBytes(Path.Combine(Config.TestDataDir, "pf8-layered.laz"));
            // At the point data (header offset 96): the chunk table's position (8 bytes), then chunk 0: its first point
            // raw (POINT14 30 bytes, RGBNIR14 8), its point count (4), POINT14 v3's nine layer sizes (36), then the RGB
            // and the NIR layer's.
            var rgb = (int)BitConverter.ToUInt32(bytes, 96) + 8 + 38 + 4 + 36;
            var nir = rgb + 4;
            Assert.That(BitConverter.ToInt32(bytes, nir), Is.GreaterThan(0), "chunk 0's NIR layer size");
            Assert.That(BitConverter.ToInt32(bytes, rgb), Is.GreaterThan(BitConverter.ToInt32(bytes, nir)), "chunk 0's RGB layer size");
            // A NIR layer of -1 bytes: the layers' buffer is one byte short of the RGB layer, and reading it into the buffer
            // throws ArgumentOutOfRangeException (Stream.Read's count).
            BitConverter.GetBytes(-1).CopyTo(bytes, nir);
            var reader = new laszip();
            using var stream = new MemoryStream(bytes);
            Assert.That(reader.open_reader_stream(stream, out _, true), Is.EqualTo(0), reader.get_error());
            try
            {
                Assert.That(reader.read_point(), Is.EqualTo(1));
                Assert.That(reader.get_error(), Does.Contain("ArgumentOutOfRangeException"), "the error names what went wrong");
            }
            finally
            {
                reader.close_reader();
            }
        }
    }
}
