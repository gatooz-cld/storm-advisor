using System;
using System.Collections.Generic;
using System.Linq;

namespace StormAdvisor
{
    /// <summary>Rectangle écran, origine en haut à gauche.</summary>
    public struct Box
    {
        public float X, Y, W, H;
        public Box(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
        public bool Hits(Box o) { return X < o.X + o.W && o.X < X + W && Y < o.Y + o.H && o.Y < Y + H; }
    }

    public static class Layout
    {
        /// <summary>
        /// Pose chaque lettre à cheval sur le coin en haut à gauche de sa carte. Si l'une d'elles toucherait un texte,
        /// toutes remontent un peu (jamais vers la gauche : elles mordraient sur la carte voisine).
        /// </summary>
        public static Box[] Place(IList<Box> cards, float size, float screenW, float screenH, IList<Box> texts)
        {
            Box[] res = null;
            foreach (var down in new[] { 0.2f, 0f, -0.2f })
            {
                res = cards.Select(c => new Box(
                    Math.Max(0, Math.Min(screenW - size, c.X + (0.2f - 0.5f) * size)),
                    Math.Max(0, Math.Min(screenH - size, c.Y + (down - 0.5f) * size)), size, size)).ToArray();
                if (!res.Any(b => texts.Any(b.Hits))) break;
            }
            return res;
        }
    }
}
