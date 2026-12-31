using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using TacSimShot.Memory;

namespace TacSimShot.Tests;

// The collections of the client's runtime. Its own ones have other fields than those of .NET.
#pragma warning disable CS0649
internal sealed class MonoList<T> { public T[]? _items; public int _size; }
internal struct MonoEntry<TKey, TValue> { public int hashCode; public int next; public TKey key; public TValue value; }
internal sealed class MonoDictionary<TKey, TValue> { public MonoEntry<TKey, TValue>[]? _entries; public int _count; public int _freeCount; }
internal struct MonoSlot<T> { public int hashCode; public int next; public T value; }
internal sealed class MonoHashSet<T> { public MonoSlot<T>[]? _slots; public int _count; public int _lastIndex; }
internal struct MonoNullable<T> { public bool hasValue; public T value; }
#pragma warning restore CS0649

/// <summary>
/// Lays objects of this test process out as the Mono runtime of the client does, with their classes and fields, so that
/// <see cref="MonoMemoryReader"/> can walk them without a game.
/// </summary>
internal sealed class FakeMonoHeap
{
    private const ulong Base = 0x10000000;
    private const BindingFlags Declared =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly MonoMemoryReader.MonoOffsets Off = new();
    private readonly byte[] _memory = new byte[16 * 1024 * 1024];
    private ulong _next = Base;
    private readonly Dictionary<Type, ulong> _classes = new();
    private readonly Dictionary<ulong, ulong> _vtables = new();
    private readonly Dictionary<object, ulong> _objects = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ulong> _unreadable = new();

    /// <summary>Runs before each read, with its address.</summary>
    public Action<ulong>? OnRead { get; set; }

    /// <summary>A field that the client does not have: it has one with another name in its place.</summary>
    public string? RenamedField { get; init; }

    public MonoMemoryReader Reader() => new(Read);

    private bool Read(ulong addr, byte[] buffer)
    {
        OnRead?.Invoke(addr);
        if (_unreadable.Contains(addr) || addr < Base || addr + (ulong)buffer.Length > Base + (ulong)_memory.Length) return false;
        Array.Copy(_memory, (long)(addr - Base), buffer, 0, buffer.Length);
        return true;
    }

    public void MakeUnreadable(ulong addr) => _unreadable.Add(addr);

    private ulong Alloc(int size)
    {
        ulong at = _next;
        _next += (ulong)((size + 15) / 16 * 16);
        return at;
    }

    private void Bytes(ulong addr, byte[] bytes) => bytes.CopyTo(_memory, (long)(addr - Base));
    public void U64(ulong addr, ulong value) => Bytes(addr, BitConverter.GetBytes(value));
    private void I32(ulong addr, int value) => Bytes(addr, BitConverter.GetBytes(value));

    private ulong CString(string text)
    {
        ulong at = Alloc(text.Length + 1);
        Bytes(at, Encoding.UTF8.GetBytes(text));
        return at;
    }

    /// <summary>The address of a field of an object that was put here.</summary>
    public ulong AddressOf(object owner, string field) =>
        _objects[owner] + (ulong)Layout(owner.GetType()).Fields.First(f => f.Field.Name == field).Offset;

    public ulong Put(object? value)
    {
        if (value == null) return 0;
        if (_objects.TryGetValue(value, out ulong known)) return known;
        if (value is string text)
        {
            ulong at = Alloc(0x14 + text.Length * 2);
            U64(at, VTable(ClassOf(typeof(string))));
            I32(at + (ulong)Off.StringLengthOffset, text.Length);
            Bytes(at + (ulong)Off.StringCharsOffset, Encoding.Unicode.GetBytes(text));
            return _objects[value] = at;
        }
        Type type = value.GetType();
        if (type.IsArray)
        {
            var array = (Array)value;
            Type element = type.GetElementType()!;
            int stride = SizeOf(element);
            ulong at = Alloc(Off.ArrayDataOffset + array.Length * stride);
            _objects[value] = at;
            U64(at, VTable(ClassOf(type)));
            I32(at + (ulong)Off.ArrayLengthOffset, array.Length);
            for (int i = 0; i < array.Length; i++)
                Write(at + (ulong)(Off.ArrayDataOffset + i * stride), element, array.GetValue(i));
            return at;
        }
        object laidOut = ToMono(value);
        if (laidOut is UnityEngine.GameObject window)
        {
            ulong native = Alloc(0x80);
            Bytes(native + (ulong)Off.GameObjectNativeActiveOffset, [(byte)(window.activeSelf ? 1 : 0)]);
            window.m_CachedPtr = native;
        }
        var layout = Layout(laidOut.GetType());
        ulong obj = Alloc(layout.Size);
        _objects[value] = obj;
        U64(obj, VTable(ClassOf(laidOut.GetType())));
        foreach (var (field, offset) in layout.Fields)
            Write(obj + (ulong)offset, field.FieldType, field.GetValue(laidOut));
        return obj;
    }

    private void Write(ulong at, Type type, object? value)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            var fields = Layout(Mono(type)).Fields;
            Bytes(at + (ulong)(fields.First(f => f.Field.Name == "hasValue").Offset - 0x10), [(byte)(value != null ? 1 : 0)]);
            if (value != null) Write(at + (ulong)(fields.First(f => f.Field.Name == "value").Offset - 0x10), inner, value);
            return;
        }
        if (!type.IsValueType) { U64(at, Put(value)); return; }
        if (type.IsEnum) { I32(at, Convert.ToInt32(value)); return; }
        switch (value)
        {
            case bool b: Bytes(at, [(byte)(b ? 1 : 0)]); return;
            case int i: I32(at, i); return;
            case long l: Bytes(at, BitConverter.GetBytes(l)); return;
            case ulong u: U64(at, u); return;
            case float f: Bytes(at, BitConverter.GetBytes(f)); return;
            case double d: Bytes(at, BitConverter.GetBytes(d)); return;
        }
        foreach (var (field, offset) in Layout(type).Fields)
            Write(at + (ulong)(offset - 0x10), field.FieldType, field.GetValue(value));
    }

    /// <summary>The type that the client's runtime has in place of this one.</summary>
    private static Type Mono(Type type)
    {
        if (!type.IsGenericType) return type;
        Type definition = type.GetGenericTypeDefinition();
        Type? mono = definition == typeof(List<>) ? typeof(MonoList<>)
            : definition == typeof(Dictionary<,>) ? typeof(MonoDictionary<,>)
            : definition == typeof(HashSet<>) ? typeof(MonoHashSet<>)
            : definition == typeof(Nullable<>) ? typeof(MonoNullable<>)
            : null;
        if (mono == null) return type;
        return type.IsGenericTypeDefinition ? mono : mono.MakeGenericType(type.GetGenericArguments());
    }

    private static object ToMono(object value)
    {
        Type type = value.GetType();
        Type mono = Mono(type);
        if (mono == type) return value;
        object made = RuntimeHelpers.GetUninitializedObject(mono);
        void Set(object on, string name, object? to) => on.GetType().GetField(name)!.SetValue(on, to);
        object?[] items = ((IEnumerable)value).Cast<object?>().ToArray();
        string rows = value is IList ? "_items" : value is IDictionary ? "_entries" : "_slots";
        Type element = mono.GetField(rows)!.FieldType.GetElementType()!;
        var array = Array.CreateInstance(element, items.Length);
        for (int i = 0; i < items.Length; i++)
        {
            object? row = items[i];
            if (rows != "_items")
            {
                object entry = RuntimeHelpers.GetUninitializedObject(element);
                Set(entry, "hashCode", i + 1);
                if (rows == "_slots") Set(entry, "value", row);
                else
                {
                    Set(entry, "key", row!.GetType().GetProperty("Key")!.GetValue(row));
                    Set(entry, "value", row.GetType().GetProperty("Value")!.GetValue(row));
                }
                row = entry;
            }
            array.SetValue(row, i);
        }
        Set(made, rows, array);
        Set(made, rows == "_items" ? "_size" : "_count", items.Length);
        if (rows == "_slots") Set(made, "_lastIndex", items.Length);
        return made;
    }

    private static int SizeOf(Type type) =>
        !type.IsValueType ? 8
        : type == typeof(bool) ? 1
        : type == typeof(int) || type == typeof(float) || type.IsEnum ? 4
        : type == typeof(long) || type == typeof(ulong) || type == typeof(double) ? 8
        : Layout(Mono(type)).Size - 0x10;

    /// <summary>Where the instance fields of a type are, after a header of 0x10 bytes that a boxed value has too.</summary>
    private static (List<(FieldInfo Field, int Offset)> Fields, int Size) Layout(Type type)
    {
        var fields = new List<(FieldInfo, int)>();
        int at = 0x10;
        var chain = new Stack<Type>();
        // The fields of a delegate are of no use to a test, and those of .NET are other ones.
        bool isDelegate = type.IsAssignableTo(typeof(Delegate));
        for (Type? t = type; !isDelegate && t != null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType) chain.Push(t);
        foreach (Type t in chain)
        {
            foreach (var field in t.GetFields(Declared).Where(f => !f.IsStatic))
            {
                int size = SizeOf(field.FieldType);
                int align = Math.Min(size is 1 or 4 ? size : 8, 8);
                at = (at + align - 1) / align * align;
                fields.Add((field, at));
                at += size;
            }
        }
        return (fields, (at + 7) / 8 * 8);
    }

    private ulong VTable(ulong cls)
    {
        if (_vtables.TryGetValue(cls, out ulong vtable)) return vtable;
        vtable = Alloc(0x80);
        U64(vtable, cls);
        return _vtables[cls] = vtable;
    }

    private ulong ClassOf(Type asked)
    {
        Type type = Mono(asked);
        if (_classes.TryGetValue(type, out ulong cls)) return cls;
        cls = Alloc(0x200);
        _classes[type] = cls;
        string name = type.Name.StartsWith("Mono", StringComparison.Ordinal) ? type.Name["Mono".Length..] : type.Name;
        U64(cls + (ulong)Off.ClassNameOffset, CString(name));
        U64(cls + (ulong)Off.ClassNamespaceOffset, CString(type.Namespace ?? string.Empty));
        I32(cls + (ulong)Off.ClassFlagsOffset, (type.IsValueType ? 4 : 0) | (type.IsEnum ? 8 : 0));
        U64(cls, type.IsArray ? ClassOf(type.GetElementType()!) : cls);
        if (type.IsGenericTypeDefinition) return cls;
        ulong own = TypeOf(type, 0);
        Bytes(cls + (ulong)Off.ClassByvalArgOffset, _memory[(int)(own - Base)..(int)(own - Base + 0x10)]);
        if (type.IsValueType) I32(cls + (ulong)Off.ClassInstanceSizeOffset, 0x10 + SizeOf(type));
        if (type.IsPrimitive || type.IsEnum || type.IsArray || type == typeof(string) || type.IsAssignableTo(typeof(Delegate))) return cls;

        if (type.BaseType is { } parent && parent != typeof(object) && parent != typeof(ValueType))
            U64(cls + (ulong)Off.ClassParentOffset, ClassOf(parent));
        var offsets = Layout(type).Fields.ToDictionary(f => f.Field.Name, f => f.Offset);
        var declared = type.GetFields(Declared);
        ulong rows = Alloc(0x20 * (declared.Length + 1));
        U64(cls + (ulong)Off.ClassFieldsOffset, rows);
        var statics = declared.Where(f => f.IsStatic && !f.IsLiteral).ToList();
        ulong staticData = Alloc(8 * statics.Count + 8);
        for (int i = 0; i < declared.Length; i++)
        {
            var field = declared[i];
            ulong row = rows + (ulong)(0x20 * i);
            U64(row, TypeOf(field.FieldType, field.IsLiteral ? 0x50 : field.IsStatic ? 0x10 : 0));
            U64(row + (ulong)Off.FieldNameOffset, CString(field.Name == RenamedField ? "_renamed" : field.Name));
            U64(row + (ulong)Off.FieldParentOffset, cls);
            int offset = field.IsStatic ? 8 * statics.IndexOf(field) : offsets[field.Name];
            I32(row + (ulong)Off.FieldOffsetOffset, field.IsLiteral ? 0 : offset);
            if (field.IsStatic && !field.IsLiteral)
                Write(staticData + (ulong)offset, field.FieldType, field.GetValue(null));
        }

        // MonoClass.vtable_size, runtime_info and the vtable with the static data behind it.
        I32(cls + (ulong)Off.ClassVtableSizeOffset, 1);
        ulong runtime = Alloc(0x10), vtable = VTable(cls);
        U64(cls + 0xD0, runtime);
        U64(runtime + 8, vtable);
        Bytes(vtable + 0x30, [4]);
        U64(vtable + 8 + (ulong)Off.VtableBaseOffset, staticData);
        return cls;
    }

    /// <summary>A MonoType: its data, its attributes and its code.</summary>
    private ulong TypeOf(Type type, int attributes)
    {
        ulong at = Alloc(0x10);
        (byte code, ulong data) =
            type == typeof(bool) ? ((byte)0x02, 0ul)
            : type == typeof(int) ? ((byte)0x08, 0ul)
            : type == typeof(long) ? ((byte)0x0A, 0ul)
            : type == typeof(ulong) ? ((byte)0x0B, 0ul)
            : type == typeof(float) ? ((byte)0x0C, 0ul)
            : type == typeof(double) ? ((byte)0x0D, 0ul)
            : type == typeof(string) ? ((byte)0x0E, 0ul)
            : type == typeof(object) ? ((byte)0x1C, 0ul)
            : type.IsArray ? ((byte)0x1D, ClassOf(type.GetElementType()!))
            : type.IsGenericType ? ((byte)0x15, GenericClass(type))
            : ((byte)(type.IsValueType ? 0x11 : 0x12), ClassOf(type));
        U64(at, data);
        Bytes(at + 8, BitConverter.GetBytes((ushort)attributes));
        Bytes(at + 0x0A, [code]);
        return at;
    }

    /// <summary>A MonoGenericClass: the open class, and at 0x20 the one that is made of it.</summary>
    private ulong GenericClass(Type type)
    {
        ulong at = Alloc(0x30);
        U64(at, ClassOf(type.GetGenericTypeDefinition()));
        U64(at + 0x20, ClassOf(type));
        return at;
    }
}
