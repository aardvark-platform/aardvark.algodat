# /// script
# requires-python = ">=3.10"
# dependencies = ["laspy[lazrs]>=2.5", "numpy"]
# ///
"""A small LAS 1.4 point format 8 LAZ in layered compression (LASzip compressor 3, items POINT14 v3, RGBNIR14 v3),
whose RGB layer is larger than its NIR layer, and the NIR layer not empty: RGB is scattered per point, NIR
rises by one every 50 points. Generated, no third-party data.
Args: the output file, the number of points."""
import sys

import laspy
import numpy as np

out, count = sys.argv[1], int(sys.argv[2])
header = laspy.LasHeader(point_format=8, version="1.4")
header.scales = np.array([0.001, 0.001, 0.001])
header.offsets = np.array([0.0, 0.0, 0.0])
las = laspy.LasData(header)
i = np.arange(count)
las.x = (i % 100) * 0.01
las.y = (i // 100) * 0.01
las.z = (i % 7) * 0.001
las.intensity = (i * 37) % 65536
las.red = (i * 2654435761) % 65536
las.green = (i * 40503) % 65536
las.blue = (i * 97) % 65536
las.nir = 1000 + i // 50
las.write(out, laz_backend=laspy.LazBackend.Lazrs)
check = laspy.read(out)
print(f"{out}: {len(check.points)} points, format {check.header.point_format.id}, nir {set(check.nir.tolist())}, red differs {len(set(check.red.tolist()))}")
