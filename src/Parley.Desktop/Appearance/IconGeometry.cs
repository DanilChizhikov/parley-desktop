using Avalonia.Media;

namespace Parley.Desktop.Appearance;

public static class IconGeometry
{
    public static Geometry Add { get; } = Geometry.Parse("M12,5 V19 M5,12 H19");
    public static Geometry Search { get; } = Geometry.Parse("M16,10 A6,6 0 1 1 4,10 A6,6 0 0 1 16,10 M14.5,14.5 L20,20");
    public static Geometry More { get; } = Geometry.Parse("M5,12 H6 M11.5,12 H12.5 M18,12 H19");
    public static Geometry Close { get; } = Geometry.Parse("M6,6 L18,18 M18,6 L6,18");
    public static Geometry Details { get; } = Geometry.Parse("M5,4 H19 Q21,4 21,6 V18 Q21,20 19,20 H5 Q3,20 3,18 V6 Q3,4 5,4 Z M15,4 V20");
    public static Geometry Attach { get; } = Geometry.Parse("M8,13 L14.5,6.5 A2.5,2.5 0 0 1 18,10 L9.5,18.5 A4,4 0 0 1 4,13 L12,5");
    public static Geometry Send { get; } = Geometry.Parse("M12,19 V5 M6,11 L12,5 L18,11");
    public static Geometry Stop { get; } = Geometry.Parse("M8,6 H16 Q18,6 18,8 V16 Q18,18 16,18 H8 Q6,18 6,16 V8 Q6,6 8,6 Z");
    public static Geometry Skip { get; } = Geometry.Parse("M6,5 L15,12 L6,19 Z M18,5 V19");
    public static Geometry ForceStop { get; } = Geometry.Parse("M8,3 H16 L21,8 V16 L16,21 H8 L3,16 V8 Z M9,9 L15,15 M15,9 L9,15");
    public static Geometry Folder { get; } = Geometry.Parse("M3,7 Q3,5 5,5 H10 L12,7 H19 Q21,7 21,9 V17 Q21,19 19,19 H5 Q3,19 3,17 Z");
    public static Geometry Chat { get; } = Geometry.Parse("M6,4 H18 Q21,4 21,7 V15 Q21,18 18,18 H10 L4,21 V17 Q3,16 3,14 V7 Q3,4 6,4 Z M7,9 H17 M7,13 H14");
    public static Geometry Back { get; } = Geometry.Parse("M19,12 H5 M11,6 L5,12 L11,18");
    public static Geometry External { get; } = Geometry.Parse("M13,4 H20 V11 M20,4 L10,14 M10,4 H6 Q4,4 4,6 V18 Q4,20 6,20 H18 Q20,20 20,18 V14");
    public static Geometry Reload { get; } = Geometry.Parse("M20,9 A8,8 0 1 0 20,15 M20,4 V9 H15");
    public static Geometry History { get; } = Geometry.Parse("M4,11 A8,8 0 1 1 6,17 M4,5 V11 H10 M12,8 V12 L15,14");
    public static Geometry Copy { get; } = Geometry.Parse("M6,15 H5 Q3,15 3,13 V5 Q3,3 5,3 H13 Q15,3 15,5 V6 M10,8 H19 Q21,8 21,10 V19 Q21,21 19,21 H10 Q8,21 8,19 V10 Q8,8 10,8 Z");
    public static Geometry Check { get; } = Geometry.Parse("M5,12 L10,17 L19,7");
    public static Geometry Circle { get; } = Geometry.Parse("M19,12 A7,7 0 1 1 5,12 A7,7 0 1 1 19,12 Z");
    public static Geometry Clock { get; } = Geometry.Parse("M19,12 A7,7 0 1 1 5,12 A7,7 0 1 1 19,12 Z M12,8 V12 L15,14");
    public static Geometry ChevronRight { get; } = Geometry.Parse("M9,6 L15,12 L9,18");
    public static Geometry ChevronDown { get; } = Geometry.Parse("M6,9 L12,15 L18,9");
    public static Geometry Usage { get; } = Geometry.Parse("M6,19 V13 M12,19 V5 M18,19 V9");
}
