using System.Globalization;
using SimEngine.WorldEditor;

switch (args)
{
    case ["new", var id, var radius, var columns, var file]:
        WorldProject.Create(id, int.Parse(radius, CultureInfo.InvariantCulture),
            int.Parse(columns, CultureInfo.InvariantCulture)).Save(file);
        break;
    case ["fork", var source, var id, var file]:
        WorldProject.Fork(source, id).Save(file);
        break;
    case ["export", var file, var output, .. var root] when root.Length <= 1:
        Console.WriteLine(PackExporter.Export(WorldProject.Load(file), output, root.FirstOrDefault()));
        break;
    default:
        Console.Error.WriteLine("new ID RADIUS_KM COLUMNS FILE | fork SCENARIO ID FILE | export FILE OUTPUT [WORLDS_ROOT]");
        return 2;
}
return 0;
