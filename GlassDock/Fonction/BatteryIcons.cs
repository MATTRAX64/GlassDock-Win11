using System.Windows;
using System.Windows.Media;

namespace GlassDock;

// Batterie dessinée en code : le remplissage suit le pourcentage exact, jusqu'au bout.
// Couleur du remplissage : vert en charge ; sinon rouge (10 % et moins), orange (25 % et moins),
// et la couleur du texte (blanc sur le thème sombre) au-dessus.
internal static class BatteryIcons
{
    private static readonly Dictionary<(byte Percent, bool Charging, Color Outline), DrawingImage> Images = new();

    private static readonly Color Green = Color.FromRgb(126, 214, 140);
    private static readonly Color Orange = Color.FromRgb(255, 149, 0);
    private static readonly Color Red = Color.FromRgb(255, 59, 48);

    internal static Color LevelColor(byte percent, bool charging, Color normal) =>
        charging ? Green : percent == 255 ? normal : percent <= 10 ? Red : percent <= 25 ? Orange : normal;

    internal static DrawingImage Get(byte percent, bool charging, Color outline)
    {
        if (percent != 255 && percent > 100) percent = 100;
        if (Images.TryGetValue((percent, charging, outline), out var existing)) return existing;

        var drawing = new DrawingGroup();
        // Même boîte de 30 par 24 que l'ancienne icône : la mise en page du dock ne bouge pas.
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 30, 24))));

        var ink = new SolidColorBrush(outline);
        // Mêmes mesures que l'ancienne icône de Windows 11 (boîte 30 x 24) : elle garde sa place à côté des autres.
        Geometry shell = new RectangleGeometry(new Rect(0.75, 5.25, 27, 13.5), 4.2, 4.2).GetWidenedPathGeometry(new Pen(Brushes.Black, 1.5));
        // La borne, à droite.
        var terminal = new RectangleGeometry(new Rect(28.2, 9.4, 1.8, 5.2), 0.9, 0.9);

        const double left = 3, top = 7.5, full = 22.5, height = 9;
        var known = percent != 255;
        var width = known ? full * percent / 100d : full;
        if (known && percent > 0) width = Math.Max(width, 1.8);
        Geometry? level = width > 0 ? new RectangleGeometry(new Rect(left, top, width, height), Math.Min(2.2, width / 2), Math.Min(2.2, width / 2)) : null;

        Geometry? bolt = null;
        if (charging)
        {
            // L'éclair d'origine, posé sur le bord du haut ; un petit vide l'entoure, comme sur l'icône de Windows.
            bolt = Geometry.Combine(Geometry.Parse("M14.062,-23.625L10.781,-17.051C10.719,-16.926 10.725,-16.803 10.799,-16.682 10.873,-16.561 10.98,-16.5 11.121,-16.5L13.5,-16.5 13.5,-12.598C13.5,-12.465 13.537,-12.357 13.611,-12.275 13.686,-12.193 13.775,-12.141 13.881,-12.117 13.986,-12.094 14.092,-12.102 14.197,-12.141 14.303,-12.18 14.383,-12.258 14.438,-12.375L17.719,-18.949C17.781,-19.074 17.775,-19.197 17.701,-19.318 17.627,-19.439 17.52,-19.5 17.379,-19.5L15,-19.5 15,-23.402C15,-23.535 14.963,-23.643 14.889,-23.725 14.814,-23.807 14.725,-23.859 14.619,-23.883 14.514,-23.906 14.41,-23.898 14.309,-23.859 14.207,-23.82 14.125,-23.742 14.062,-23.625z"), Geometry.Empty, GeometryCombineMode.Union, new TranslateTransform(0, 24));
            var gap = Geometry.Combine(bolt, bolt.GetWidenedPathGeometry(new Pen(Brushes.Black, 3) { LineJoin = PenLineJoin.Round }), GeometryCombineMode.Union, null);
            shell = Geometry.Combine(shell, gap, GeometryCombineMode.Exclude, null);
            if (level is not null) level = Geometry.Combine(level, gap, GeometryCombineMode.Exclude, null);
        }

        drawing.Children.Add(new GeometryDrawing(ink, null, shell));
        drawing.Children.Add(new GeometryDrawing(ink, null, terminal));
        if (level is not null)
        {
            var color = LevelColor(percent, charging, outline);
            drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(known ? color : Color.FromArgb(90, color.R, color.G, color.B)), null, level));
        }
        if (bolt is not null) drawing.Children.Add(new GeometryDrawing(ink, null, bolt));

        var image = new DrawingImage(drawing);
        image.Freeze();
        if (Images.Count > 600) Images.Clear();
        Images.Add((percent, charging, outline), image);
        return image;
    }
}
