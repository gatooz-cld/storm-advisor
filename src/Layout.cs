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

    /// <summary>Une fenêtre ouverte où des choix ont été trouvés.</summary>
    public struct Seen { public float ShownAt; public int Cards; }

    public static class Layout
    {
        /// <summary>
        /// Plusieurs fenêtres peuvent être ouvertes l'une derrière l'autre : la bonne est la dernière ouverte
        /// dont les cartes sont à l'écran, pas celle qui a le plus de cartes. Renvoie -1 si la liste est vide.
        /// </summary>
        public static int Front(IList<Seen> w)
        {
            int best = -1;
            for (int i = 0; i < w.Count; i++)
            {
                if (best < 0) { best = i; continue; }
                Seen a = w[i], b = w[best];
                if (a.Cards > 0 != b.Cards > 0 ? a.Cards > 0 : a.ShownAt != b.ShownAt ? a.ShownAt > b.ShownAt : a.Cards > b.Cards) best = i;
            }
            return best;
        }

        /// <summary>
        /// Une autre fenêtre cache-t-elle le choix ? Oui si, sur la plupart des points des cartes, l'élément au premier plan
        /// n'appartient pas à la fenêtre du choix. Une infobulle sur une seule carte ne suffit donc pas.
        /// « wasFront » : on n'y croit que si la fenêtre a déjà été vue au premier plan, sinon la mesure n'est pas fiable.
        /// </summary>
        public static bool Covered(int mine, int others, ref bool wasFront)
        {
            if (mine > others) wasFront = true;
            return wasFront && others > mine;
        }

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
