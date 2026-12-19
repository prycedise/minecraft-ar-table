using ArTable.Viewer;
using NUnit.Framework;
using UnityEngine;

namespace ArTable.Tests
{
    public class Polygon2DTests
    {
        private static readonly Vector2[] Square = { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) };

        // an L shape: the square minus its top-right quarter
        private static readonly Vector2[] LShape = { new(-1, -1), new(1, -1), new(1, 0), new(0, 0), new(0, 1), new(-1, 1) };

        [TestCase(0f, 0f, true)]
        [TestCase(0.9f, -0.9f, true)]
        [TestCase(1.1f, 0f, false)]
        [TestCase(0f, -2f, false)]
        public void InsideSquare(float x, float y, bool expected)
        {
            Assert.AreEqual(expected, Polygon2D.Contains(new Vector2(x, y), Square));
        }

        [Test]
        public void WindingOrderDoesNotMatter()
        {
            var reversed = (Vector2[])Square.Clone();
            System.Array.Reverse(reversed);
            Assert.IsTrue(Polygon2D.Contains(Vector2.zero, reversed));
        }

        [TestCase(-0.5f, 0.5f, true)]
        [TestCase(0.5f, -0.5f, true)]
        [TestCase(0.5f, 0.5f, false)] // the missing corner
        public void Concave(float x, float y, bool expected)
        {
            Assert.AreEqual(expected, Polygon2D.Contains(new Vector2(x, y), LShape));
        }

        [Test]
        public void TooFewPoints()
        {
            Assert.IsFalse(Polygon2D.Contains(Vector2.zero, new[] { new Vector2(-1, -1), new Vector2(1, 1) }));
            Assert.IsFalse(Polygon2D.Contains(Vector2.zero, null));
        }
    }
}
