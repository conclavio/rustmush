using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace TacSimShot.Memory;

/// <summary>
/// 100% read-only (PROCESS_VM_READ | PROCESS_QUERY_INFORMATION) MonoBleedingEdge runtime
/// introspection reader for Unity 6 / Mono 64-bit Windows processes.
/// Dynamically discovers Mono struct offsets from mono-2.0-bdwgc.dll exports and looks up
/// C# fields by name via MonoClassField metadata so rebuilds never break field offsets.
/// </summary>
public sealed class MonoMemoryReader : IDisposable
{
    private const uint PROCESS_VM_READ = 0x0010;
    private const uint PROCESS_QUERY_INFORMATION = 0x0400;
    private const uint DONT_RESOLVE_DLL_REFERENCES = 0x00000001;

    private const ushort FIELD_ATTRIBUTE_STATIC = 0x0010;
    private const ushort FIELD_ATTRIBUTE_LITERAL = 0x0040;

    // MonoTypeEnum values (ECMA-335 / Mono metadata)
    private const byte MONO_TYPE_BOOLEAN = 0x02;
    private const byte MONO_TYPE_CHAR = 0x03;
    private const byte MONO_TYPE_I1 = 0x04;
    private const byte MONO_TYPE_U1 = 0x05;
    private const byte MONO_TYPE_I2 = 0x06;
    private const byte MONO_TYPE_U2 = 0x07;
    private const byte MONO_TYPE_I4 = 0x08;
    private const byte MONO_TYPE_U4 = 0x09;
    private const byte MONO_TYPE_I8 = 0x0A;
    private const byte MONO_TYPE_U8 = 0x0B;
    private const byte MONO_TYPE_R4 = 0x0C;
    private const byte MONO_TYPE_R8 = 0x0D;
    private const byte MONO_TYPE_STRING = 0x0E;
    private const byte MONO_TYPE_VALUETYPE = 0x11;
    private const byte MONO_TYPE_CLASS = 0x12;
    private const byte MONO_TYPE_GENERICINST = 0x15;
    private const byte MONO_TYPE_OBJECT = 0x1C;
    private const byte MONO_TYPE_SZARRAY = 0x1D;

    private const int MaxListItems = 256;
    private const int MaxDictionaryItems = 128;
    private const int MaxJsonDepth = 40;
    /// <summary>The key under which an object says how many of its entries were not read.</summary>
    private const string MoreKey = "<more>";

    public sealed record MonoFieldInfo(
        string Name,
        uint Offset,
        ulong MonoTypePtr,
        byte TypeCode,
        ushort Attrs,
        ulong TypeDataPtr)
    {
        public bool IsStatic => (Attrs & FIELD_ATTRIBUTE_STATIC) != 0;
        public bool IsLiteral => (Attrs & FIELD_ATTRIBUTE_LITERAL) != 0;
    }

    public sealed class MonoOffsets
    {
        public ulong RootDomainRva;
        public ulong LoadedAssembliesRva;
        public int AssemblyImageOffset = 0x60;
        public int ImageNameOffset = 0x30;
        public int ClassParentOffset = 0x30;
        public int ClassImageOffset = 0x40;
        public int ClassNameOffset = 0x48;
        public int ClassNamespaceOffset = 0x50;
        public int ClassVtableSizeOffset = 0x5C;
        public int ClassFieldsOffset = 0x98;
        public int ClassByvalArgOffset = 0xB8;
        public int ClassInstanceSizeOffset = 0x1C;
        public int ClassFlagsOffset = 0x20;
        public int FieldNameOffset = 0x08;
        public int FieldParentOffset = 0x10;
        public int FieldOffsetOffset = 0x18;
        public int VtableBaseOffset = 0x48;
        public int StringLengthOffset = 0x10;
        public int StringCharsOffset = 0x14;
        public int ArrayLengthOffset = 0x18;
        public int ArrayDataOffset = 0x20;
        public int ImageClassCacheOffset = -1;
        public int ClassNextCacheOffset = -1;
        public int ClassRuntimeInfoOffset = -1;
        public int GameObjectNativeActiveOffset = 0x4E;
        public int GameObjectNativeNameOffset = 0x58;
    }

    private IntPtr _processHandle;
    private Func<ulong, byte[], bool> _readMemory;
    private ulong _monoBase;
    private readonly MonoOffsets _off = new();
    private readonly Dictionary<ulong, Dictionary<string, MonoFieldInfo>> _fieldCache = new();
    private readonly Dictionary<ulong, string> _classNameCache = new();
    private readonly Dictionary<string, ulong> _imageCache = new(StringComparer.Ordinal);
    private readonly Dictionary<(ulong img, string name), ulong> _classLookupCache = new();
    private readonly Dictionary<ulong, ulong> _staticDataCache = new();

    public bool IsAttached => _processHandle != IntPtr.Zero && _monoBase != 0 && _off.LoadedAssembliesRva != 0;
    public int ProcessId { get; private set; }
    public MonoOffsets Offsets => _off;

    /// <summary>"Class.field" of each name that was asked for and that this client does not have.</summary>
    public SortedSet<string> MissingFields { get; } = new(StringComparer.Ordinal);

    /// <summary>How many reads of an address that looked good failed. The value of such a read is 0.</summary>
    public int FailedReads { get; private set; }

    /// <summary>Fills the buffer from an address of the game. Tests give a memory of their own.</summary>
    internal MonoMemoryReader(Func<ulong, byte[], bool> readMemory) => _readMemory = readMemory;

    public static MonoMemoryReader? TryAttach(int pid, out string status)
    {
        string? monoDllPath = null;
        ulong monoBase = 0;

        try
        {
            using var proc = Process.GetProcessById(pid);
            foreach (ProcessModule mod in proc.Modules)
            {
                if (mod.ModuleName.Equals("mono-2.0-bdwgc.dll", StringComparison.OrdinalIgnoreCase))
                {
                    monoBase = (ulong)mod.BaseAddress.ToInt64();
                    monoDllPath = mod.FileName;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            status = $"Cannot enumerate modules for PID {pid}: {ex.Message}";
            return null;
        }

        if (monoBase == 0 || string.IsNullOrEmpty(monoDllPath))
        {
            status = "mono-2.0-bdwgc.dll not loaded (process may not be a Unity Mono build).";
            return null;
        }

        IntPtr hProc = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero)
        {
            status = $"OpenProcess(PROCESS_VM_READ) failed (Win32 error {Marshal.GetLastWin32Error()}).";
            return null;
        }

        var reader = new MonoMemoryReader((addr, buffer) =>
            ReadProcessMemory(hProc, new IntPtr((long)addr), buffer, buffer.Length, out IntPtr read) &&
            read.ToInt32() == buffer.Length)
        {
            _processHandle = hProc,
            _monoBase = monoBase,
            ProcessId = pid
        };

        if (!reader.ResolveOffsetsFromMonoDll(monoDllPath, out string? resolveErr))
        {
            reader.Dispose();
            status = resolveErr ?? "Failed to resolve Mono runtime offsets.";
            return null;
        }

        if (!reader.ProbeLoadedImages(out string? probeErr))
        {
            reader.Dispose();
            status = probeErr ?? "Failed to read loaded Mono assemblies.";
            return null;
        }

        status = $"Attached read-only to PID {pid} ({reader._imageCache.Count} Mono assemblies).";
        return reader;
    }

    public void Dispose()
    {
        if (_processHandle != IntPtr.Zero)
        {
            _readMemory = (_, _) => false;
            CloseHandle(_processHandle);
            _processHandle = IntPtr.Zero;
        }
    }

    private bool ResolveOffsetsFromMonoDll(string monoDllPath, out string? error)
    {
        IntPtr hMod = LoadLibraryEx(monoDllPath, IntPtr.Zero, DONT_RESOLVE_DLL_REFERENCES);
        if (hMod == IntPtr.Zero)
        {
            error = $"LoadLibraryEx('{monoDllPath}') failed (Win32 error {Marshal.GetLastWin32Error()}).";
            return false;
        }

        try
        {
            // mono_get_root_domain: 48 8B 05 <disp32> C3
            if (TryReadExportBytes(hMod, "mono_get_root_domain", 16, out ulong rootFnRva, out byte[]? bRoot) &&
                TryMatchRipRelativeMov(bRoot!, 0x05, out int rootInsEnd, out int rootDisp))
            {
                _off.RootDomainRva = (ulong)((long)rootFnRva + rootInsEnd + rootDisp);
            }

            // mono_assembly_foreach: scan for 48 8B 0D <disp32> E8 (mov rcx, [rip+disp]; call ...)
            if (TryReadExportBytes(hMod, "mono_assembly_foreach", 96, out ulong foreachRva, out byte[]? bForeach))
            {
                for (int i = 0; i <= bForeach!.Length - 8; i++)
                {
                    if (bForeach[i] == 0x48 && bForeach[i + 1] == 0x8B && bForeach[i + 2] == 0x0D && bForeach[i + 7] == 0xE8)
                    {
                        int disp = BitConverter.ToInt32(bForeach, i + 3);
                        _off.LoadedAssembliesRva = (ulong)((long)foreachRva + i + 7 + disp);
                        break;
                    }
                }
            }

            if (_off.LoadedAssembliesRva == 0)
            {
                error = "Could not locate loaded_assemblies global in mono_assembly_foreach.";
                return false;
            }

            // Simple 1-instruction accessors: 48 8B 41 <imm8> C3
            if (TryParseRcxImm8Load(hMod, "mono_assembly_get_image", out int asmImg)) _off.AssemblyImageOffset = asmImg;
            if (TryParseRcxImm8Load(hMod, "mono_image_get_name", out int imgName)) _off.ImageNameOffset = imgName;
            if (TryParseRcxImm8Load(hMod, "mono_class_get_name", out int clsName)) _off.ClassNameOffset = clsName;
            if (TryParseRcxImm8Load(hMod, "mono_class_get_namespace", out int clsNs)) _off.ClassNamespaceOffset = clsNs;
            if (TryParseRcxImm8Load(hMod, "mono_class_get_parent", out int clsParent)) _off.ClassParentOffset = clsParent;
            if (TryParseRcxImm8Load(hMod, "mono_field_get_name", out int fldName)) _off.FieldNameOffset = fldName;

            // mono_string_length: 8B 41 <imm8> C3
            if (TryReadExportBytes(hMod, "mono_string_length", 8, out _, out byte[]? bStrLen) &&
                bStrLen![0] == 0x8B && bStrLen[1] == 0x41)
                _off.StringLengthOffset = bStrLen[2];

            // mono_string_chars: 48 8D 41 <imm8> C3
            if (TryReadExportBytes(hMod, "mono_string_chars", 8, out _, out byte[]? bStrCh) &&
                bStrCh![0] == 0x48 && bStrCh[1] == 0x8D && bStrCh[2] == 0x41)
                _off.StringCharsOffset = bStrCh[3];

            // mono_array_length: 8B 41 <imm8> C3
            if (TryReadExportBytes(hMod, "mono_array_length", 8, out _, out byte[]? bArrLen) &&
                bArrLen![0] == 0x8B && bArrLen[1] == 0x41)
                _off.ArrayLengthOffset = bArrLen[2];

            // mono_class_get_fields: 48 8B 83 <imm32>
            if (TryReadExportBytes(hMod, "mono_class_get_fields", 140, out _, out byte[]? bGetFields))
            {
                for (int i = 0; i <= bGetFields!.Length - 7; i++)
                {
                    if (bGetFields[i] == 0x48 && bGetFields[i + 1] == 0x8B && bGetFields[i + 2] == 0x83)
                    {
                        int off = BitConverter.ToInt32(bGetFields, i + 3);
                        if (off >= 0x40 && off <= 0x200)
                        {
                            _off.ClassFieldsOffset = off;
                            break;
                        }
                    }
                }
            }

            // mono_vtable_get_static_field_data: 48 63 40 <vtSizeOff> 48 8B 44 C1 <vtBaseOff>
            if (TryReadExportBytes(hMod, "mono_vtable_get_static_field_data", 32, out _, out byte[]? bStatic))
            {
                for (int i = 0; i <= bStatic!.Length - 9; i++)
                {
                    if (bStatic[i] == 0x48 && bStatic[i + 1] == 0x63 && bStatic[i + 2] == 0x40 &&
                        bStatic[i + 4] == 0x48 && bStatic[i + 5] == 0x8B && bStatic[i + 6] == 0x44 && bStatic[i + 7] == 0xC1)
                    {
                        _off.ClassVtableSizeOffset = bStatic[i + 3];
                        _off.VtableBaseOffset = bStatic[i + 8];
                        break;
                    }
                }
            }

            error = null;
            return true;
        }
        finally
        {
            FreeLibrary(hMod);
        }
    }

    private static bool TryReadExportBytes(IntPtr hMod, string name, int length, out ulong rva, out byte[]? bytes)
    {
        rva = 0;
        bytes = null;
        IntPtr proc = GetProcAddress(hMod, name);
        if (proc == IntPtr.Zero) return false;
        rva = (ulong)(proc.ToInt64() - hMod.ToInt64());
        bytes = new byte[length];
        Marshal.Copy(proc, bytes, 0, length);
        return true;
    }

    private static bool TryMatchRipRelativeMov(byte[] bytes, byte modRmByte, out int instructionEnd, out int disp32)
    {
        for (int i = 0; i <= bytes.Length - 7; i++)
        {
            if (bytes[i] == 0x48 && bytes[i + 1] == 0x8B && bytes[i + 2] == modRmByte)
            {
                disp32 = BitConverter.ToInt32(bytes, i + 3);
                instructionEnd = i + 7;
                return true;
            }
        }
        instructionEnd = 0;
        disp32 = 0;
        return false;
    }

    private static bool TryParseRcxImm8Load(IntPtr hMod, string exportName, out int offset)
    {
        offset = 0;
        if (!TryReadExportBytes(hMod, exportName, 8, out _, out byte[]? buf)) return false;
        if (buf![0] == 0x48 && buf[1] == 0x8B && buf[2] == 0x41)
        {
            offset = buf[3];
            return true;
        }
        return false;
    }

    private bool ProbeLoadedImages(out string? error)
    {
        ulong node = ReadU64(_monoBase + _off.LoadedAssembliesRva);
        if (!IsValidPtr(node))
        {
            error = "loaded_assemblies list head is null or unreadable.";
            return false;
        }

        int guard = 0;
        while (IsValidPtr(node) && guard++ < 512)
        {
            ulong asm = ReadU64(node);
            ulong next = ReadU64(node + 8);
            if (IsValidPtr(asm))
            {
                ulong img = ReadU64(asm + (ulong)_off.AssemblyImageOffset);
                if (IsValidPtr(img))
                {
                    string? name = ReadCString(ReadU64(img + (ulong)_off.ImageNameOffset));
                    if (!string.IsNullOrEmpty(name))
                        _imageCache[name] = img;
                }
            }
            node = next;
        }

        if (_imageCache.Count == 0)
        {
            error = "No Mono assemblies found in loaded_assemblies.";
            return false;
        }

        error = null;
        return true;
    }

    public ulong FindImage(string imageName) =>
        _imageCache.TryGetValue(imageName, out ulong img) ? img : 0;

    public ulong FindClass(ulong imagePtr, string className, string? expectedNamespace = null)
    {
        if (!IsValidPtr(imagePtr)) return 0;
        var key = (imagePtr, expectedNamespace == null ? className : $"{expectedNamespace}.{className}");
        if (_classLookupCache.TryGetValue(key, out ulong cached))
            return cached;

        if (_off.ImageClassCacheOffset < 0)
            DiscoverClassCacheLayout(imagePtr);

        if (_off.ImageClassCacheOffset < 0)
            return 0;

        ulong ccBase = imagePtr + (ulong)_off.ImageClassCacheOffset;
        uint size = ReadU32(ccBase + 0x18);
        ulong table = ReadU64(ccBase + 0x20);
        if (size == 0 || size > 131072 || !IsValidPtr(table))
            return 0;

        ulong found = 0;
        for (uint b = 0; b < size && found == 0; b++)
        {
            ulong cur = ReadU64(table + b * 8);
            int chainGuard = 0;
            while (IsValidPtr(cur) && chainGuard++ < 64)
            {
                string? name = ReadCString(ReadU64(cur + (ulong)_off.ClassNameOffset));
                if (name == className)
                {
                    if (expectedNamespace == null ||
                        ReadCString(ReadU64(cur + (ulong)_off.ClassNamespaceOffset)) == expectedNamespace)
                    {
                        found = cur;
                        break;
                    }
                }
                if (_off.ClassNextCacheOffset < 0)
                    break;
                cur = ReadU64(cur + (ulong)_off.ClassNextCacheOffset);
            }
        }

        if (found != 0)
            _classLookupCache[key] = found;
        return found;
    }

    private void DiscoverClassCacheLayout(ulong sampleImage)
    {
        for (int off = 0x300; off <= 0x700; off += 8)
        {
            ulong ccBase = sampleImage + (ulong)off;
            uint size = ReadU32(ccBase + 0x18);
            uint entries = ReadU32(ccBase + 0x1C);
            ulong table = ReadU64(ccBase + 0x20);
            if (size < 16 || size > 131072 || entries < 4 || entries > 50000 || !IsValidPtr(table))
                continue;

            int validBuckets = 0;
            for (uint i = 0; i < Math.Min(size, 64u); i++)
            {
                ulong cls = ReadU64(table + i * 8);
                if (!IsValidPtr(cls)) continue;
                if (ReadU64(cls + (ulong)_off.ClassImageOffset) == sampleImage)
                {
                    string? nm = ReadCString(ReadU64(cls + (ulong)_off.ClassNameOffset));
                    if (!string.IsNullOrEmpty(nm))
                        validBuckets++;
                }
            }

            if (validBuckets >= 3)
            {
                _off.ImageClassCacheOffset = off;
                DiscoverNextClassCacheOffset(sampleImage, table, size);
                return;
            }
        }
    }

    private void DiscoverNextClassCacheOffset(ulong imagePtr, ulong table, uint size)
    {
        // next_class_cache is a linked-list pointer in MonoClass around +0x100..+0x170
        // (preferring the offset that gives clean acyclic chains where every next node has image==imagePtr
        // and total walked nodes matches MonoInternalHashTable.num_entries closely!).
        uint expectedEntries = ReadU32(imagePtr + (ulong)_off.ImageClassCacheOffset + 0x1C);
        int bestOff = -1;
        long bestDiff = long.MaxValue;

        for (int noff = 0xD0; noff <= 0x170; noff += 8)
        {
            int walked = 0;
            bool bad = false;
            var seen = new HashSet<ulong>();
            for (uint b = 0; b < size && !bad; b++)
            {
                ulong cur = ReadU64(table + b * 8);
                int g = 0;
                while (IsValidPtr(cur))
                {
                    if (g++ > 48 || !seen.Add(cur)) { bad = true; break; }
                    if (ReadU64(cur + (ulong)_off.ClassImageOffset) != imagePtr) { bad = true; break; }
                    walked++;
                    cur = ReadU64(cur + (ulong)noff);
                }
            }

            if (!bad && walked >= expectedEntries / 2)
            {
                long diff = Math.Abs(walked - (long)expectedEntries);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestOff = noff;
                }
            }
        }

        _off.ClassNextCacheOffset = bestOff >= 0 ? bestOff : 0x148;
    }

    public ulong GetStaticFieldData(ulong classPtr)
    {
        if (!IsValidPtr(classPtr)) return 0;
        if (_staticDataCache.TryGetValue(classPtr, out ulong cached))
            return cached;

        int vtableSize = ReadI32(classPtr + (ulong)_off.ClassVtableSizeOffset);
        if (vtableSize <= 0 || vtableSize > 4096)
            return 0;

        if (_off.ClassRuntimeInfoOffset >= 0)
        {
            ulong sd = TryReadStaticDataAtRuntimeInfoOffset(classPtr, _off.ClassRuntimeInfoOffset, vtableSize);
            if (IsValidPtr(sd))
            {
                _staticDataCache[classPtr] = sd;
                return sd;
            }
        }

        // Probe MonoClass.runtime_info (usually +0xD0): runtime_info->domain_vtables[0] points to a MonoVTable
        // whose +0x00 == classPtr and (flags at +0x30) has bit 0x04 (initialized) set and static_data != 0.
        // A wrong guess may point at nothing. That is no failed read of the game's state.
        int failed = FailedReads;
        for (int roff = 0xA0; roff <= 0x140; roff += 8)
        {
            ulong sd = TryReadStaticDataAtRuntimeInfoOffset(classPtr, roff, vtableSize);
            FailedReads = failed;
            if (IsValidPtr(sd))
            {
                _off.ClassRuntimeInfoOffset = roff;
                _staticDataCache[classPtr] = sd;
                return sd;
            }
        }

        return 0;
    }

    private ulong TryReadStaticDataAtRuntimeInfoOffset(ulong classPtr, int roff, int vtableSize)
    {
        ulong ri = ReadU64(classPtr + (ulong)roff);
        if (!IsValidPtr(ri) || ri == classPtr) return 0;
        uint maxDomain = ReadU16(ri);
        if (maxDomain > 16) return 0;
        ulong vt = ReadU64(ri + 0x08);
        if (!IsValidPtr(vt) || vt == classPtr) return 0;
        if (ReadU64(vt) != classPtr) return 0;
        byte flags = ReadU8(vt + 0x30);
        if ((flags & 0x04) == 0) return 0;
        ulong staticData = ReadU64(vt + (ulong)(vtableSize * 8) + (ulong)_off.VtableBaseOffset);
        return IsValidPtr(staticData) ? staticData : 0;
    }

    public Dictionary<string, MonoFieldInfo> GetFields(ulong classPtr)
    {
        if (!IsValidPtr(classPtr)) return new Dictionary<string, MonoFieldInfo>();
        if (_fieldCache.TryGetValue(classPtr, out var cached))
            return cached;

        var map = new Dictionary<string, MonoFieldInfo>(StringComparer.Ordinal);
        ulong cur = classPtr;
        int depth = 0;
        while (IsValidPtr(cur) && depth++ < 16)
        {
            ulong fieldsPtr = ReadU64(cur + (ulong)_off.ClassFieldsOffset);
            if (IsValidPtr(fieldsPtr))
            {
                for (int i = 0; i < 1200; i++)
                {
                    ulong f = fieldsPtr + (ulong)(i * 0x20);
                    if (ReadU64(f + (ulong)_off.FieldParentOffset) != cur)
                        break;
                    // What lies behind the last field can look like one more. It has no name, and is no failed read of the state.
                    int failed = FailedReads;
                    string? name = ReadCString(ReadU64(f + (ulong)_off.FieldNameOffset));
                    FailedReads = failed;
                    if (string.IsNullOrEmpty(name)) continue;
                    uint offset = ReadU32(f + (ulong)_off.FieldOffsetOffset);
                    ulong typePtr = ReadU64(f);
                    byte typeCode = IsValidPtr(typePtr) ? ReadU8(typePtr + 0x0A) : (byte)0;
                    ushort attrs = IsValidPtr(typePtr) ? ReadU16(typePtr + 0x08) : (ushort)0;
                    ulong typeData = IsValidPtr(typePtr) ? ReadU64(typePtr) : 0;
                    if (!map.ContainsKey(name))
                        map[name] = new MonoFieldInfo(name, offset, typePtr, typeCode, attrs, typeData);
                }
            }
            ulong parent = ReadU64(cur + (ulong)_off.ClassParentOffset);
            if (parent == cur) break;
            cur = parent;
        }

        _fieldCache[classPtr] = map;
        return map;
    }

    public ulong GetObjectClass(ulong objPtr)
    {
        if (!IsValidPtr(objPtr)) return 0;
        ulong vt = ReadU64(objPtr);
        if (!IsValidPtr(vt)) return 0;
        return ReadU64(vt);
    }

    public string GetClassName(ulong classPtr)
    {
        if (!IsValidPtr(classPtr)) return string.Empty;
        if (_classNameCache.TryGetValue(classPtr, out string? cached))
            return cached;
        string name = ReadCString(ReadU64(classPtr + (ulong)_off.ClassNameOffset)) ?? string.Empty;
        _classNameCache[classPtr] = name;
        return name;
    }

    public string GetClassNamespace(ulong classPtr) =>
        IsValidPtr(classPtr) ? (ReadCString(ReadU64(classPtr + (ulong)_off.ClassNamespaceOffset)) ?? string.Empty) : string.Empty;

    public bool IsValueType(ulong classPtr) =>
        IsValidPtr(classPtr) && ((ReadU32(classPtr + (ulong)_off.ClassFlagsOffset) >> 2) & 1) != 0;

    public bool IsEnum(ulong classPtr) =>
        IsValidPtr(classPtr) && ((ReadU32(classPtr + (ulong)_off.ClassFlagsOffset) >> 3) & 1) != 0;

    public int GetInstanceSize(ulong classPtr) =>
        IsValidPtr(classPtr) ? ReadI32(classPtr + (ulong)_off.ClassInstanceSizeOffset) : 0;

    /// <summary>
    /// Finds a field by name. A name that is not there, or that is static where an instance field is wanted,
    /// goes into <see cref="MissingFields"/>: a newer client must not read as a closed window or an empty list.
    /// </summary>
    private bool TryFindField(ulong objPtr, string fieldName, bool isStatic, out MonoFieldInfo field)
    {
        field = null!;
        return IsValidPtr(objPtr) && TryFindFieldOf(GetObjectClass(objPtr), fieldName, isStatic, out field);
    }

    private bool TryFindFieldOf(ulong cls, string fieldName, bool isStatic, out MonoFieldInfo field)
    {
        field = null!;
        var fields = GetFields(cls);
        if (fields.Count == 0) return false;
        if (fields.TryGetValue(fieldName, out var found) && found.IsStatic == isStatic)
        {
            field = found;
            return true;
        }
        MissingFields.Add($"{GetClassName(cls)}.{fieldName}");
        return false;
    }

    public ulong ReadObjectFieldPtr(ulong objPtr, string fieldName) =>
        TryFindField(objPtr, fieldName, isStatic: false, out var f) ? ReadU64(objPtr + f.Offset) : 0;

    /// <summary>Where an instance field of a class or a struct is, counted from the header that an object has.</summary>
    public uint? ReadFieldOffset(ulong classPtr, string fieldName) =>
        TryFindFieldOf(classPtr, fieldName, isStatic: false, out var f) ? f.Offset : null;

    public string? ReadStringField(ulong objPtr, string fieldName)
    {
        ulong strPtr = ReadObjectFieldPtr(objPtr, fieldName);
        return ReadMonoString(strPtr);
    }

    public int? ReadInt32Field(ulong objPtr, string fieldName) =>
        TryFindField(objPtr, fieldName, isStatic: false, out var f) ? ReadI32(objPtr + f.Offset) : null;

    /// <summary>Reads a static field of the object's class.</summary>
    public int? ReadStaticInt32Field(ulong objPtr, string fieldName)
    {
        if (!TryFindField(objPtr, fieldName, isStatic: true, out var f)) return null;
        ulong staticData = GetStaticFieldData(GetObjectClass(objPtr));
        return IsValidPtr(staticData) ? ReadI32(staticData + f.Offset) : null;
    }

    public ulong? ReadUInt64Field(ulong objPtr, string fieldName) =>
        TryFindField(objPtr, fieldName, isStatic: false, out var f) ? ReadU64(objPtr + f.Offset) : null;

    public bool? ReadBoolField(ulong objPtr, string fieldName) =>
        TryFindField(objPtr, fieldName, isStatic: false, out var f) ? ReadU8(objPtr + f.Offset) != 0 : null;

    public string? ReadUnityUiText(ulong textObjPtr)
    {
        if (!IsValidPtr(textObjPtr)) return null;
        return ReadStringField(textObjPtr, "m_Text");
    }

    public string? ReadUnityUiTextField(ulong ownerObjPtr, string fieldName)
    {
        ulong textObj = ReadObjectFieldPtr(ownerObjPtr, fieldName);
        return ReadUnityUiText(textObj);
    }

    /// <summary>
    /// Reads Unity native GameObject.m_IsActive via m_CachedPtr.
    /// </summary>
    public bool IsUnityGameObjectActive(ulong gameObjectPtr)
    {
        if (!IsValidPtr(gameObjectPtr)) return false;
        ulong nativePtr = ReadU64(gameObjectPtr + 0x10); // UnityEngine.Object.m_CachedPtr
        if (!IsValidPtr(nativePtr)) return false;
        return ReadU8(nativePtr + (ulong)_off.GameObjectNativeActiveOffset) != 0;
    }

    public bool IsUnityGameObjectFieldActive(ulong ownerObjPtr, string fieldName)
    {
        ulong go = ReadObjectFieldPtr(ownerObjPtr, fieldName);
        return IsUnityGameObjectActive(go);
    }

    public string? ReadUnityGameObjectName(ulong gameObjectPtr)
    {
        if (!IsValidPtr(gameObjectPtr)) return null;
        ulong nativePtr = ReadU64(gameObjectPtr + 0x10);
        if (!IsValidPtr(nativePtr)) return null;
        ulong namePtr = ReadU64(nativePtr + (ulong)_off.GameObjectNativeNameOffset);
        return ReadCString(namePtr, 128);
    }

    /// <summary>
    /// Calibrates the native Unity GameObject m_IsActive byte offset using known-active and
    /// known-inactive HUD GameObjects, keeping +0x4E as the verified Unity 6000 default.
    /// </summary>
    public void CalibrateGameObjectActiveOffset(IEnumerable<ulong> knownActiveGos, IEnumerable<ulong> knownInactiveGos)
    {
        var activeBufs = new List<byte[]>();
        var inactiveBufs = new List<byte[]>();

        foreach (ulong go in knownActiveGos)
        {
            if (!IsValidPtr(go)) continue;
            ulong nat = ReadU64(go + 0x10);
            if (!IsValidPtr(nat)) continue;
            var buf = new byte[0x80];
            if (ReadBytes(nat, buf)) activeBufs.Add(buf);
        }

        foreach (ulong go in knownInactiveGos)
        {
            if (!IsValidPtr(go)) continue;
            ulong nat = ReadU64(go + 0x10);
            if (!IsValidPtr(nat)) continue;
            var buf = new byte[0x80];
            if (ReadBytes(nat, buf)) inactiveBufs.Add(buf);
        }

        if (activeBufs.Count == 0 || inactiveBufs.Count == 0) return;

        // First confirm current offset (0x4E) still matches
        if (MatchesActiveInactive(activeBufs, inactiveBufs, _off.GameObjectNativeActiveOffset))
            return;

        for (int off = 0x30; off < 0x78; off++)
        {
            if (MatchesActiveInactive(activeBufs, inactiveBufs, off))
            {
                _off.GameObjectNativeActiveOffset = off;
                return;
            }
        }
    }

    private static bool MatchesActiveInactive(List<byte[]> active, List<byte[]> inactive, int off)
    {
        foreach (var b in active) if (b[off] != 1) return false;
        foreach (var b in inactive) if (b[off] != 0) return false;
        return true;
    }

    public List<string> ReadStringList(ulong listObjPtr, int maxItems = 256)
    {
        var result = new List<string>();
        if (!IsValidPtr(listObjPtr)) return result;
        var fields = GetFields(GetObjectClass(listObjPtr));
        if (!fields.TryGetValue("_size", out var fSize) || !fields.TryGetValue("_items", out var fItems))
            return result;
        int size = ReadI32(listObjPtr + fSize.Offset);
        ulong arr = ReadU64(listObjPtr + fItems.Offset);
        if (size <= 0 || !IsValidPtr(arr)) return result;
        int cap = ReadI32(arr + (ulong)_off.ArrayLengthOffset);
        int n = Math.Min(Math.Min(size, cap), maxItems);
        for (int i = 0; i < n; i++)
        {
            string? s = ReadMonoString(ReadU64(arr + (ulong)_off.ArrayDataOffset + (ulong)(i * 8)));
            if (s != null) result.Add(s);
        }
        return result;
    }

    /// <summary>The array of a List, and how many of its places are in use.</summary>
    public (ulong Array, int Count) ReadListArray(ulong listObjPtr)
    {
        ulong arr = ReadObjectFieldPtr(listObjPtr, "_items");
        return IsValidPtr(arr) ? (arr, Math.Min(ReadInt32Field(listObjPtr, "_size") ?? 0, ReadI32(arr + (ulong)_off.ArrayLengthOffset))) : (0, 0);
    }

    /// <summary>The addresses of the elements of a List of objects.</summary>
    public List<ulong> ReadObjectPtrList(ulong listObjPtr)
    {
        var result = new List<ulong>();
        var (arr, n) = ReadListArray(listObjPtr);
        for (int i = 0; i < n; i++)
        {
            ulong element = ReadU64(arr + (ulong)_off.ArrayDataOffset + (ulong)(i * 8));
            if (IsValidPtr(element)) result.Add(element);
        }
        return result;
    }

    public List<string> ReadStringHashSet(ulong hashSetPtr, int maxItems = 512)
    {
        var result = new List<string>();
        if (!IsValidPtr(hashSetPtr)) return result;
        var fields = GetFields(GetObjectClass(hashSetPtr));
        if (!fields.TryGetValue("_slots", out var fSlots))
            return result;
        int lastIndex = fields.TryGetValue("_lastIndex", out var fLast)
            ? ReadI32(hashSetPtr + fLast.Offset)
            : (fields.TryGetValue("_count", out var fCnt) ? ReadI32(hashSetPtr + fCnt.Offset) : 0);
        ulong slots = ReadU64(hashSetPtr + fSlots.Offset);
        if (!IsValidPtr(slots) || lastIndex <= 0) return result;
        int len = ReadI32(slots + (ulong)_off.ArrayLengthOffset);
        int n = Math.Min(Math.Min(lastIndex, len), maxItems);
        for (int i = 0; i < n; i++)
        {
            ulong entryAddr = slots + (ulong)_off.ArrayDataOffset + (ulong)(i * 16);
            int hashCode = ReadI32(entryAddr);
            ulong valPtr = ReadU64(entryAddr + 8);
            if (hashCode >= 0 && IsValidPtr(valPtr))
            {
                string? s = ReadMonoString(valPtr);
                if (s != null) result.Add(s);
            }
        }
        return result;
    }

    public Dictionary<string, ulong> ReadStringPtrDictionary(ulong dictPtr, int maxItems = 256)
    {
        var result = new Dictionary<string, ulong>(StringComparer.Ordinal);
        if (!IsValidPtr(dictPtr)) return result;
        var fields = GetFields(GetObjectClass(dictPtr));
        if (!fields.TryGetValue("_count", out var fCount) || !fields.TryGetValue("_entries", out var fEntries))
            return result;
        int count = ReadI32(dictPtr + fCount.Offset);
        ulong entries = ReadU64(dictPtr + fEntries.Offset);
        if (count <= 0 || !IsValidPtr(entries)) return result;
        int arrLen = ReadI32(entries + (ulong)_off.ArrayLengthOffset);
        int limit = Math.Min(arrLen, Math.Min(count + 64, maxItems * 2));
        for (int i = 0; i < limit && result.Count < maxItems; i++)
        {
            ulong ba = entries + (ulong)_off.ArrayDataOffset + (ulong)(i * 24);
            int hc = ReadI32(ba);
            ulong kp = ReadU64(ba + 8);
            ulong vp = ReadU64(ba + 16);
            if (hc >= 0 && IsValidPtr(kp))
            {
                string? k = ReadMonoString(kp);
                if (k != null && !result.ContainsKey(k))
                    result[k] = vp;
            }
        }
        return result;
    }

    /// <summary>How many entries a Dictionary or a HashSet holds.</summary>
    public int CountEntries(ulong collectionPtr)
    {
        if (!IsValidPtr(collectionPtr)) return 0;
        var fields = GetFields(GetObjectClass(collectionPtr));
        int count = fields.TryGetValue("_count", out var fCount) ? ReadI32(collectionPtr + fCount.Offset) : 0;
        // A dictionary counts the entries that it has freed too.
        int free = fields.TryGetValue("_freeCount", out var fFree) ? ReadI32(collectionPtr + fFree.Offset) : 0;
        return Math.Max(0, count - free);
    }

    // What stands in the JSON where the walk ended, so that it does not look like data that the client does not have.
    private static JsonNode DepthMark() => JsonValue.Create("<depth>");
    private static JsonNode CycleMark() => JsonValue.Create("<cycle>");
    private static JsonNode UnreadMark(string type) => JsonValue.Create($"<unread: {type}>");
    private static JsonNode MoreMark(int count) => JsonValue.Create($"<+{count} more>");

    /// <summary>
    /// Losslessly reconstructs a live TacSim.Core.JsonNode tree from target memory into System.Text.Json.Nodes.JsonNode.
    /// A value whose field was not found is &lt;unread: JsonNode&gt;, because a null is a value that the client does not know.
    /// </summary>
    /// <param name="skipKeys">Keys of the outermost object that are not read.</param>
    public JsonNode? ReadTacSimJsonNode(ulong nodePtr, int depth = 0, ICollection<string>? skipKeys = null)
    {
        if (!IsValidPtr(nodePtr)) return null;
        if (depth > MaxJsonDepth) return DepthMark();
        ulong cls = GetObjectClass(nodePtr);
        bool Find(string name, out MonoFieldInfo field) => TryFindFieldOf(cls, name, isStatic: false, out field);
        if (!Find("<Kind>k__BackingField", out var fKind))
            return UnreadMark("JsonNode");

        int kind = ReadI32(nodePtr + fKind.Offset);
        switch (kind)
        {
            case 0: // Null
                return null;
            case 1: // Bool
                return Find("_boolVal", out var fb)
                    ? JsonValue.Create(ReadU8(nodePtr + fb.Offset) != 0)
                    : UnreadMark("JsonNode");
            case 2: // Int
                {
                    bool knowsUlong = Find("_hasUlongVal", out var fhu) & Find("_ulongVal", out var ful);
                    if (knowsUlong && ReadU8(nodePtr + fhu.Offset) != 0)
                        return JsonValue.Create(ReadU64(nodePtr + ful.Offset));
                    if (!Find("_intVal", out var fi)) return UnreadMark("JsonNode");
                    long n = ReadI64(nodePtr + fi.Offset);
                    // The client puts the largest long here for each ulong that does not fit.
                    return knowsUlong || n != long.MaxValue ? JsonValue.Create(n) : UnreadMark("JsonNode");
                }
            case 3: // Float
                if (Find("_floatVal", out var ff))
                {
                    double d = ReadF64(nodePtr + ff.Offset);
                    return double.IsNaN(d) || double.IsInfinity(d) ? null : JsonValue.Create(d);
                }
                return UnreadMark("JsonNode");
            case 4: // String
                return Find("_strVal", out var fs)
                    ? JsonValue.Create(ReadMonoString(ReadU64(nodePtr + fs.Offset)))
                    : UnreadMark("JsonNode");
            case 5: // Array
                {
                    if (!Find("_arrVal", out var fa)) return UnreadMark("JsonNode");
                    var arr = new JsonArray();
                    ulong listObj = ReadU64(nodePtr + fa.Offset);
                    if (IsValidPtr(listObj))
                    {
                        var lf = GetFields(GetObjectClass(listObj));
                        if (lf.TryGetValue("_size", out var fsz) && lf.TryGetValue("_items", out var fit))
                        {
                            int sz = ReadI32(listObj + fsz.Offset);
                            ulong items = ReadU64(listObj + fit.Offset);
                            int cap = IsValidPtr(items) ? ReadI32(items + (ulong)_off.ArrayLengthOffset) : 0;
                            int n = Math.Min(Math.Min(sz, cap), 4096);
                            for (int i = 0; i < n; i++)
                            {
                                ulong elem = ReadU64(items + (ulong)_off.ArrayDataOffset + (ulong)(i * 8));
                                arr.Add(ReadTacSimJsonNode(elem, depth + 1));
                            }
                            if (sz > n) arr.Add(MoreMark(sz - n));
                        }
                    }
                    return arr;
                }
            case 6: // Object
                {
                    if (!Find("_objVal", out var fo)) return UnreadMark("JsonNode");
                    var obj = new JsonObject();
                    ulong dictObj = ReadU64(nodePtr + fo.Offset);
                    var entries = ReadStringPtrDictionary(dictObj, 4096);
                    foreach (var kv in entries)
                    {
                        if (skipKeys?.Contains(kv.Key) == true) continue;
                        obj[kv.Key] = ReadTacSimJsonNode(kv.Value, depth + 1);
                    }
                    int left = CountEntries(dictObj) - entries.Count;
                    if (left > 0) obj[MoreKey] = MoreMark(left);
                    return obj;
                }
            default:
                return null;
        }
    }

    /// <summary>
    /// Generic, cycle-safe, depth-bounded Mono object serializer for POCO models like
    /// MushRoomView, MushQuestsPanel, TacSimTradeAndShipState, MarketListingRow, HoldCargoLot, etc.
    /// Automatically handles TacSim.Core.JsonNode, System.String, List&lt;T&gt;, T[], Dictionary&lt;string, T&gt;,
    /// HashSet&lt;string&gt;, structs/valuetypes, enums, and skips delegates/UnityEngine internals.
    /// Where it stops, it writes &lt;depth&gt;, &lt;cycle&gt;, &lt;unread: type&gt; or &lt;+N more&gt;. A nullable value that
    /// has none is a null, and any other reference that is null is left out.
    /// </summary>
    public JsonNode? SerializeManagedObject(
        ulong objPtr,
        int maxDepth = 5,
        HashSet<string>? skipFieldNames = null,
        HashSet<ulong>? visited = null)
    {
        if (!IsValidPtr(objPtr)) return null;
        ulong cls = GetObjectClass(objPtr);
        if (!IsValidPtr(cls)) return null;

        string clsName = GetClassName(cls);
        string clsNs = GetClassNamespace(cls);

        if (clsName == "String" && clsNs == "System")
            return JsonValue.Create(ReadMonoString(objPtr));

        // Skip delegates, events, threads, tasks, sockets, locks, regexes, UnityEngine components
        if (ShouldSkipClass(clsName, clsNs))
            return null;

        if (maxDepth < 0) return DepthMark();
        visited ??= new HashSet<ulong>();
        if (!visited.Add(objPtr)) return CycleMark();
        try
        {
            return SerializeObjectBody(objPtr, cls, clsName, clsNs, maxDepth, skipFieldNames, visited);
        }
        finally
        {
            // It holds the way down to this object, and not all that was seen: two fields can hold the same object.
            visited.Remove(objPtr);
        }
    }

    private JsonNode? SerializeObjectBody(
        ulong objPtr,
        ulong cls,
        string clsName,
        string clsNs,
        int maxDepth,
        HashSet<string>? skipFieldNames,
        HashSet<ulong> visited)
    {
        if (clsName == "JsonNode" && clsNs == "TacSim.Core")
            return ReadTacSimJsonNode(objPtr);

        if (clsName.StartsWith("List`1", StringComparison.Ordinal))
            return SerializeManagedList(objPtr, maxDepth, skipFieldNames, visited);

        if (clsName.StartsWith("HashSet`1", StringComparison.Ordinal))
        {
            var arr = new JsonArray();
            foreach (var s in ReadStringHashSet(objPtr, MaxListItems))
                arr.Add(JsonValue.Create(s));
            if (arr.Count == MaxListItems && CountEntries(objPtr) > arr.Count)
                arr.Add(MoreMark(CountEntries(objPtr) - arr.Count));
            return arr;
        }

        if (clsName.StartsWith("Dictionary`2", StringComparison.Ordinal))
            return SerializeStringKeyedDictionary(objPtr, maxDepth, skipFieldNames, visited);

        if (clsName.EndsWith("[]", StringComparison.Ordinal))
            return SerializeManagedArray(objPtr, cls, maxDepth, skipFieldNames, visited);

        var fields = GetFields(cls);
        var jsonObj = new JsonObject();
        foreach (var kv in fields)
        {
            var f = kv.Value;
            if (f.IsStatic || f.IsLiteral) continue;
            string cleanName = CleanBackingFieldName(f.Name);
            if (skipFieldNames != null && (skipFieldNames.Contains(f.Name) || skipFieldNames.Contains(cleanName)))
                continue;
            if (f.Name.StartsWith("On", StringComparison.Ordinal) && f.TypeCode == MONO_TYPE_CLASS)
                continue; // skip C# event delegates

            JsonNode? val = ReadTypedValueAtAddress(objPtr + f.Offset, f.TypeCode, f.TypeDataPtr, maxDepth - 1, skipFieldNames, visited);
            if (val != null || IsNullable(f))
                jsonObj[ToCamelCase(cleanName)] = val;
        }

        return jsonObj;
    }

    private JsonNode? SerializeValueTypeAt(
        ulong valueAddr,
        ulong structCls,
        int maxDepth,
        HashSet<string>? skipFieldNames,
        HashSet<ulong> visited)
    {
        if (!IsValidPtr(structCls)) return null;
        if (IsEnum(structCls))
            return JsonValue.Create(ReadI32(valueAddr));

        string clsName = GetClassName(structCls);
        string clsNs = GetClassNamespace(structCls);
        if (clsName == "Decimal" && clsNs == "System")
        {
            var df = GetFields(structCls);
            if (df.TryGetValue("flags", out var fFlags) &&
                df.TryGetValue("hi", out var fHi) &&
                df.TryGetValue("lo", out var fLo) &&
                df.TryGetValue("mid", out var fMid))
            {
                int flags = ReadI32(valueAddr + fFlags.Offset - 0x10);
                int hi = ReadI32(valueAddr + fHi.Offset - 0x10);
                int lo = ReadI32(valueAddr + fLo.Offset - 0x10);
                int mid = ReadI32(valueAddr + fMid.Offset - 0x10);
                bool isNeg = (flags & unchecked((int)0x80000000)) != 0;
                byte scale = (byte)((flags >> 16) & 0x7F);
                if (scale <= 28)
                    return JsonValue.Create(new decimal(lo, mid, hi, isNeg, scale));
            }
            return UnreadMark(clsName);
        }
        if (clsName.StartsWith("Nullable`1", StringComparison.Ordinal))
        {
            var nf = GetFields(structCls);
            if (nf.TryGetValue("hasValue", out var fHas) && nf.TryGetValue("value", out var fVal))
            {
                bool has = ReadU8(valueAddr + fHas.Offset - 0x10) != 0;
                if (!has) return null;
                return ReadTypedValueAtAddress(valueAddr + fVal.Offset - 0x10, fVal.TypeCode, fVal.TypeDataPtr, maxDepth, skipFieldNames, visited);
            }
            return UnreadMark(clsName);
        }
        if (ShouldSkipClass(clsName, clsNs))
            return null;
        if (maxDepth < 0) return DepthMark();

        var fields = GetFields(structCls);
        var obj = new JsonObject();
        foreach (var kv in fields)
        {
            var f = kv.Value;
            if (f.IsStatic || f.IsLiteral) continue;
            if (f.Offset < 0x10) continue;
            string cleanName = CleanBackingFieldName(f.Name);
            if (skipFieldNames != null && (skipFieldNames.Contains(f.Name) || skipFieldNames.Contains(cleanName)))
                continue;
            ulong fieldAddr = valueAddr + (f.Offset - 0x10);
            JsonNode? val = ReadTypedValueAtAddress(fieldAddr, f.TypeCode, f.TypeDataPtr, maxDepth - 1, skipFieldNames, visited);
            if (val != null || IsNullable(f))
                obj[ToCamelCase(cleanName)] = val;
        }
        return obj;
    }

    private bool IsNullable(MonoFieldInfo field) =>
        field.TypeCode == MONO_TYPE_GENERICINST && GetClassName(ReadU64(field.TypeDataPtr)) == "Nullable`1";

    private JsonNode? ReadTypedValueAtAddress(
        ulong addr,
        byte typeCode,
        ulong typeDataPtr,
        int maxDepth,
        HashSet<string>? skipFieldNames,
        HashSet<ulong> visited)
    {
        switch (typeCode)
        {
            case MONO_TYPE_BOOLEAN:
                return JsonValue.Create(ReadU8(addr) != 0);
            case MONO_TYPE_CHAR:
                return JsonValue.Create(((char)ReadU16(addr)).ToString());
            case MONO_TYPE_I1:
                return JsonValue.Create((sbyte)ReadU8(addr));
            case MONO_TYPE_U1:
                return JsonValue.Create(ReadU8(addr));
            case MONO_TYPE_I2:
                return JsonValue.Create((short)ReadU16(addr));
            case MONO_TYPE_U2:
                return JsonValue.Create(ReadU16(addr));
            case MONO_TYPE_I4:
                return JsonValue.Create(ReadI32(addr));
            case MONO_TYPE_U4:
                return JsonValue.Create(ReadU32(addr));
            case MONO_TYPE_I8:
                return JsonValue.Create(ReadI64(addr));
            case MONO_TYPE_U8:
                return JsonValue.Create(ReadU64(addr));
            case MONO_TYPE_R4:
                {
                    float f = ReadF32(addr);
                    return float.IsNaN(f) || float.IsInfinity(f) ? null : JsonValue.Create(Math.Round(f, 4));
                }
            case MONO_TYPE_R8:
                {
                    double d = ReadF64(addr);
                    return double.IsNaN(d) || double.IsInfinity(d) ? null : JsonValue.Create(Math.Round(d, 6));
                }
            case MONO_TYPE_STRING:
                {
                    ulong sp = ReadU64(addr);
                    return IsValidPtr(sp) ? JsonValue.Create(ReadMonoString(sp)) : null;
                }
            case MONO_TYPE_VALUETYPE:
                return SerializeValueTypeAt(addr, typeDataPtr, maxDepth, skipFieldNames, visited);
            case MONO_TYPE_CLASS:
            case MONO_TYPE_OBJECT:
            case MONO_TYPE_SZARRAY:
            case MONO_TYPE_GENERICINST:
                {
                    // Note: GenericInst can be a valuetype (like Nullable<T> or ValueTuple<...>) or a reference type (List<T>, Dictionary<K,V>)
                    if (typeCode == MONO_TYPE_GENERICINST && IsValidPtr(typeDataPtr))
                    {
                        ulong genCls = ReadU64(typeDataPtr); // MonoGenericClass.container_class
                        if (IsValidPtr(genCls) && IsValueType(genCls))
                        {
                            ulong inst = ReadU64(typeDataPtr + 0x20); // MonoGenericClass.cached_class
                            string name = GetClassName(genCls);
                            return IsValueType(inst) && GetClassName(inst) == name
                                ? SerializeValueTypeAt(addr, inst, maxDepth, skipFieldNames, visited)
                                : UnreadMark(name);
                        }
                    }
                    ulong ptr = ReadU64(addr);
                    return IsValidPtr(ptr) ? SerializeManagedObject(ptr, maxDepth, skipFieldNames, visited) : null;
                }
            default:
                return null;
        }
    }

    private JsonArray SerializeManagedList(ulong listPtr, int maxDepth, HashSet<string>? skipFieldNames, HashSet<ulong> visited)
    {
        var arr = new JsonArray();
        if (maxDepth < 0) return arr;
        var lf = GetFields(GetObjectClass(listPtr));
        if (!lf.TryGetValue("_size", out var fSize) || !lf.TryGetValue("_items", out var fItems))
            return arr;
        int size = ReadI32(listPtr + fSize.Offset);
        ulong itemsArr = ReadU64(listPtr + fItems.Offset);
        if (size <= 0 || !IsValidPtr(itemsArr)) return arr;
        ulong itemsCls = GetObjectClass(itemsArr);
        int cap = ReadI32(itemsArr + (ulong)_off.ArrayLengthOffset);
        int count = Math.Min(Math.Min(size, cap), MaxListItems);
        SerializeArrayElements(itemsArr, itemsCls, count, maxDepth, skipFieldNames, visited, arr);
        if (size > count) arr.Add(MoreMark(size - count));
        return arr;
    }

    private JsonArray SerializeManagedArray(ulong arrPtr, ulong arrCls, int maxDepth, HashSet<string>? skipFieldNames, HashSet<ulong> visited)
    {
        var arr = new JsonArray();
        if (maxDepth < 0) return arr;
        int length = ReadI32(arrPtr + (ulong)_off.ArrayLengthOffset);
        int len = Math.Min(length, MaxListItems);
        if (len <= 0) return arr;
        SerializeArrayElements(arrPtr, arrCls, len, maxDepth, skipFieldNames, visited, arr);
        if (length > len) arr.Add(MoreMark(length - len));
        return arr;
    }

    private void SerializeArrayElements(
        ulong arrPtr,
        ulong arrCls,
        int count,
        int maxDepth,
        HashSet<string>? skipFieldNames,
        HashSet<ulong> visited,
        JsonArray output)
    {
        ulong elemCls = ReadU64(arrCls); // MonoClass.element_class at +0x00
        if (!IsValidPtr(elemCls)) return;

        if (!IsValueType(elemCls))
        {
            for (int i = 0; i < count; i++)
            {
                ulong elemPtr = ReadU64(arrPtr + (ulong)_off.ArrayDataOffset + (ulong)(i * 8));
                if (!IsValidPtr(elemPtr))
                {
                    output.Add(null);
                    continue;
                }
                output.Add(SerializeManagedObject(elemPtr, maxDepth - 1, skipFieldNames, visited));
            }
        }
        else
        {
            int elemSize = Math.Max(1, GetInstanceSize(elemCls) - 0x10);
            byte elemTypeCode = ReadU8(elemCls + (ulong)_off.ClassByvalArgOffset + 0x0A);
            for (int i = 0; i < count; i++)
            {
                ulong elemAddr = arrPtr + (ulong)_off.ArrayDataOffset + (ulong)(i * elemSize);
                if (elemTypeCode is MONO_TYPE_VALUETYPE or MONO_TYPE_GENERICINST)
                    output.Add(SerializeValueTypeAt(elemAddr, elemCls, maxDepth - 1, skipFieldNames, visited));
                else
                    output.Add(ReadTypedValueAtAddress(elemAddr, elemTypeCode, elemCls, maxDepth - 1, skipFieldNames, visited));
            }
        }
    }

    private JsonObject? SerializeStringKeyedDictionary(ulong dictPtr, int maxDepth, HashSet<string>? skipFieldNames, HashSet<ulong> visited)
    {
        if (maxDepth < 0) return null;
        var df = GetFields(GetObjectClass(dictPtr));
        if (!df.TryGetValue("_count", out var fCount) || !df.TryGetValue("_entries", out var fEntries))
            return null;

        int count = ReadI32(dictPtr + fCount.Offset);
        ulong entriesArr = ReadU64(dictPtr + fEntries.Offset);
        if (count <= 0 || !IsValidPtr(entriesArr)) return new JsonObject();

        ulong entriesCls = GetObjectClass(entriesArr);
        ulong entryElemCls = ReadU64(entriesCls); // MonoClass.element_class
        if (!IsValidPtr(entryElemCls)) return null;

        var ef = GetFields(entryElemCls);
        if (!ef.TryGetValue("hashCode", out var fHash) ||
            !ef.TryGetValue("key", out var fKey) ||
            !ef.TryGetValue("value", out var fVal))
            return null;

        // Only serialize string-keyed dictionaries cleanly; skip tuple/int/object-keyed internal caches
        if (fKey.TypeCode != MONO_TYPE_STRING)
            return null;

        int stride = Math.Max(16, GetInstanceSize(entryElemCls) - 0x10);
        int arrLen = ReadI32(entriesArr + (ulong)_off.ArrayLengthOffset);
        int limit = Math.Min(arrLen, count);
        var obj = new JsonObject();

        for (int i = 0; i < limit; i++)
        {
            if (obj.Count == MaxDictionaryItems)
            {
                int left = CountEntries(dictPtr) - obj.Count;
                if (left > 0) obj[MoreKey] = MoreMark(left);
                break;
            }
            ulong ba = entriesArr + (ulong)_off.ArrayDataOffset + (ulong)(i * stride);
            int hc = ReadI32(ba + (fHash.Offset - 0x10));
            if (hc < 0) continue;
            ulong kp = ReadU64(ba + (fKey.Offset - 0x10));
            if (!IsValidPtr(kp)) continue;
            string? k = ReadMonoString(kp);
            if (string.IsNullOrEmpty(k) || obj.ContainsKey(k)) continue;
            ulong valAddr = ba + (fVal.Offset - 0x10);
            obj[k] = ReadTypedValueAtAddress(valAddr, fVal.TypeCode, fVal.TypeDataPtr, maxDepth - 1, skipFieldNames, visited);
        }
        return obj;
    }

    private static bool ShouldSkipClass(string clsName, string clsNs)
    {
        if (clsNs.StartsWith("UnityEngine", StringComparison.Ordinal)) return true;
        if (clsNs.StartsWith("System.Threading", StringComparison.Ordinal)) return true;
        if (clsNs.StartsWith("System.Text.RegularExpressions", StringComparison.Ordinal)) return true;
        if (clsNs.StartsWith("System.Net", StringComparison.Ordinal)) return true;
        if (clsName.Contains("Action") || clsName.Contains("Func`") || clsName.Contains("Delegate")) return true;
        return false;
    }

    private static string CleanBackingFieldName(string raw)
    {
        if (raw.StartsWith('<'))
        {
            int end = raw.IndexOf('>');
            if (end > 1) return raw.Substring(1, end - 1);
        }
        return raw.TrimStart('_');
    }

    private static string ToCamelCase(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        if (name.Length == 1) return name.ToLowerInvariant();
        if (char.IsLower(name[0])) return name;
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    public static bool IsValidPtr(ulong addr) => addr >= 0x10000 && addr <= 0x7FFFFFFFFFFF;

    public bool ReadBytes(ulong addr, byte[] buffer)
    {
        if (!IsValidPtr(addr)) return false;
        if (_readMemory(addr, buffer)) return true;
        FailedReads++;
        return false;
    }

    public byte ReadU8(ulong addr) { var b = new byte[1]; return ReadBytes(addr, b) ? b[0] : (byte)0; }
    public ushort ReadU16(ulong addr) { var b = new byte[2]; return ReadBytes(addr, b) ? BitConverter.ToUInt16(b, 0) : (ushort)0; }
    public uint ReadU32(ulong addr) { var b = new byte[4]; return ReadBytes(addr, b) ? BitConverter.ToUInt32(b, 0) : 0; }
    public int ReadI32(ulong addr) { var b = new byte[4]; return ReadBytes(addr, b) ? BitConverter.ToInt32(b, 0) : 0; }
    public ulong ReadU64(ulong addr) { var b = new byte[8]; return ReadBytes(addr, b) ? BitConverter.ToUInt64(b, 0) : 0; }
    public long ReadI64(ulong addr) { var b = new byte[8]; return ReadBytes(addr, b) ? BitConverter.ToInt64(b, 0) : 0; }
    public float ReadF32(ulong addr) { var b = new byte[4]; return ReadBytes(addr, b) ? BitConverter.ToSingle(b, 0) : 0f; }
    public double ReadF64(ulong addr) { var b = new byte[8]; return ReadBytes(addr, b) ? BitConverter.ToDouble(b, 0) : 0d; }

    public string? ReadCString(ulong addr, int maxBytes = 128)
    {
        if (!IsValidPtr(addr)) return null;
        var buf = new byte[maxBytes];
        if (!_readMemory(addr, buf))
        {
            // A short name can stand at the very end of the memory that is mapped.
            buf = new byte[(int)Math.Min((ulong)maxBytes, 0x1000 - addr % 0x1000)];
            if (!ReadBytes(addr, buf)) return null;
        }
        int n = Array.IndexOf(buf, (byte)0);
        return Encoding.UTF8.GetString(buf, 0, n < 0 ? buf.Length : n);
    }

    public string? ReadMonoString(ulong addr)
    {
        if (!IsValidPtr(addr)) return null;
        int len = ReadI32(addr + (ulong)_off.StringLengthOffset);
        if (len < 0 || len > 2 * 1024 * 1024) return null;
        if (len == 0) return string.Empty;
        var buf = new byte[len * 2];
        if (!ReadBytes(addr + (ulong)_off.StringCharsOffset, buf)) return null;
        return Encoding.Unicode.GetString(buf);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int dwSize, out IntPtr lpNumberOfBytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string lpFileName, IntPtr hFile, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FreeLibrary(IntPtr hModule);
}
