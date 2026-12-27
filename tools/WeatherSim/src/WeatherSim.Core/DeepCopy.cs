using System.Reflection;
using System.Runtime.CompilerServices;
using WeatherSim.Geography;

namespace WeatherSim;

/// <summary>A field that a copy starts without.</summary>
[AttributeUsage(AttributeTargets.Field)]
sealed class NotCopiedAttribute : Attribute;

/// <summary>Copies an object with everything it refers to, private fields included, so new layers are copied right without any work.</summary>
static class DeepCopy
{
    static readonly MethodInfo Shallow = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;
    /// <summary>These never change, so original and copy can share them. Layers also compare options by identity.</summary>
    static bool Shared(Type t) => t == typeof(string) || t == typeof(SimOptions) || t == typeof(PlanetData) || t == typeof(GroundType) || t == typeof(QuakeZone) || t == typeof(PlateEdge) || t == typeof(Volcano) || typeof(MemberInfo).IsAssignableFrom(t);

    public static T Of<T>(T original) where T : class => (T)Copy(original, new(ReferenceEqualityComparer.Instance))!;

    static object? Copy(object? x, Dictionary<object, object> done)
    {
        if (x == null) return null;
        var type = x.GetType();
        if (type.IsPrimitive || type.IsEnum || Shared(type)) return x;
        if (!type.IsValueType && done.TryGetValue(x, out var copied)) return copied;
        if (x is Delegate) throw new NotSupportedException($"A simulation that holds a {type.Name} (a function) cannot be copied. Mark the field [NotCopied] or store it elsewhere.");
        if (x is Array array)
        {
            var clone = (Array)array.Clone(); done[x] = clone;
            var item = type.GetElementType()!;
            if (Plain(item)) return clone;
            if (array.Rank != 1) throw new NotSupportedException($"Cannot copy {type}.");
            for (int i = 0; i < clone.Length; i++) clone.SetValue(Copy(array.GetValue(i), done), i);
            return clone;
        }
        object result = Shallow.Invoke(x, null)!;
        if (!type.IsValueType) done[x] = result;
        for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (field.IsDefined(typeof(NotCopiedAttribute))) { field.SetValue(result, field.FieldType.IsValueType ? RuntimeHelpers.GetUninitializedObject(field.FieldType) : null); continue; }
                if (!Plain(field.FieldType)) field.SetValue(result, Copy(field.GetValue(x), done));
            }
        return result;
    }

    /// <summary>Holds no references, so copying its bits is enough.</summary>
    static bool Plain(Type t) => t.IsPrimitive || t.IsEnum || t.IsPointer || t.IsValueType && t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).All(f => Plain(f.FieldType));
}
