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
        public bool HasCenterOf(Box o) { float x = o.X + o.W / 2, y = o.Y + o.H / 2; return x >= X && x <= X + W && y >= Y && y <= Y + H; }
    }

    public static class Layout
    {
        /// <summary>
        /// Place les lettres sous les cartes, à la même hauteur pour toute une rangée, sans toucher ni texte, ni bouton, ni carte.
        /// Une lettre gênée se décale sur le côté, sous sa carte. Si une carte de la rangée n'a pas de place,
        /// toute la rangée vaut null : ses notes vont dans le panneau en haut à gauche.
        /// </summary>
        public static Box?[] Place(IList<Box> cards, float size, float screenW, float screenH, IEnumerable<Box> texts, IEnumerable<Box> buttons)
        {
            var res = new Box?[cards.Count];
            // Un bouton dans une carte (ou la carte elle-même) n'est pas un obstacle.
            var busy = texts.Concat(buttons.Where(b => !cards.Any(c => c.HasCenterOf(b) || b.HasCenterOf(c)))).Concat(cards).ToList();
            var left = Enumerable.Range(0, cards.Count).OrderBy(i => cards[i].Y).ToList();
            while (left.Count > 0)
            {
                var first = cards[left[0]];
                var row = left.Where(i => Math.Min(cards[i].Y + cards[i].H, first.Y + first.H) - Math.Max(cards[i].Y, first.Y) > 0.5f * Math.Min(cards[i].H, first.H)).ToList();
                if (row.Count == 0) row.Add(left[0]);
                left.RemoveAll(row.Contains);
                float bottom = row.Max(i => cards[i].Y + cards[i].H);
                for (int step = 0; step < 6; step++)
                {
                    float y = bottom + size * (0.12f + 0.3f * step);
                    if (y + size > screenH) break;
                    var spots = row.Select(i => Spot(cards[i], y, size, screenW, busy)).ToList();
                    if (spots.Any(s => s == null)) continue;
                    for (int k = 0; k < row.Count; k++) { res[row[k]] = spots[k]; busy.Add(spots[k].Value); }
                    break;
                }
            }
            return res;
        }

        static Box? Spot(Box card, float y, float size, float screenW, List<Box> busy)
        {
            float room = Math.Max(0, (card.W - size) / 2), mid = card.X + card.W / 2 - size / 2;
            foreach (var shift in new[] { 0f, -0.5f, 0.5f, -1f, 1f })
            {
                var b = new Box(mid + shift * room, y, size, size);
                if (b.X >= 0 && b.X + size <= screenW && !busy.Any(b.Hits)) return b;
            }
            return null;
        }
    }
}
