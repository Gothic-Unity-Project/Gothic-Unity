using Gothic.Core.Extensions;
using NUnit.Framework;
using UnityEngine;

namespace Gothic.Tests.EditMode.SaveGames
{
    /// <summary>
    /// The bounding box of a world item in a save: Gothic doesn't draw items with a wrong one.
    /// </summary>
    public class BoundsExtensionTest
    {
        // Off-center like most item meshes, e.g. a sword's pivot is at its grip.
        private static readonly Bounds _meshBounds = new(new Vector3(1, 0, 0), new Vector3(4, 2, 1));

        [Test]
        public void ToWorldBounds_NotRotated_IsMovedOnly()
        {
            AssertBounds(new Vector3(11, 20, 30), new Vector3(4, 2, 1),
                _meshBounds.ToWorldBounds(new Vector3(10, 20, 30), Quaternion.identity));
        }

        [Test]
        public void ToWorldBounds_QuarterTurn_SwapsSidesAndMovesCenter()
        {
            AssertBounds(new Vector3(10, 20, 29), new Vector3(1, 2, 4),
                _meshBounds.ToWorldBounds(new Vector3(10, 20, 30), Quaternion.Euler(0, 90, 0)));
        }

        [Test]
        public void ToWorldBounds_Tilted_ContainsAllCorners()
        {
            var position = new Vector3(-5, 3, 7);
            var rotation = Quaternion.Euler(20, 50, 70);
            var worldBounds = _meshBounds.ToWorldBounds(position, rotation);
            worldBounds.Expand(0.001f);

            for (var i = 0; i < 8; i++)
            {
                var sign = new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1);
                var corner = _meshBounds.center + Vector3.Scale(_meshBounds.extents, sign);
                Assert.IsTrue(worldBounds.Contains(position + rotation * corner), $"Corner {i}");
            }
        }

        private static void AssertBounds(Vector3 center, Vector3 size, Bounds actual)
        {
            Assert.Less(Vector3.Distance(center, actual.center), 0.001f, $"center {actual.center}");
            Assert.Less(Vector3.Distance(size, actual.size), 0.001f, $"size {actual.size}");
        }
    }
}
