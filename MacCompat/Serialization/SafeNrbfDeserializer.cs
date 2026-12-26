// GARbro-macOS - Safe allowlisted NRBF deserializer replacing BinaryFormatter on .NET 10
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Formats.Nrbf;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

namespace GameRes.MacCompat.Serialization
{
    /// <summary>
    /// Reads legacy .NET BinaryFormatter (NRBF) payloads using Microsoft's System.Formats.Nrbf
    /// without invoking BinaryFormatter or allowing arbitrary type instantiation.
    /// Only types from explicitly allowlisted GARbro assemblies and basic BCL collections/primitives are constructed.
    /// </summary>
    public sealed class SafeNrbfDeserializer
    {
        private readonly Dictionary<string, Assembly> m_allowedAssemblies;
        private readonly Dictionary<string, Type> m_typeCache = new Dictionary<string, Type>(StringComparer.Ordinal);
        private readonly Dictionary<SerializationRecordId, object> m_instances = new Dictionary<SerializationRecordId, object>();
        private readonly List<object> m_deserializedObjects = new List<object>();
        private readonly List<(IDictionary Dictionary, object Key)> m_unresolvedValues = new();
        public IReadOnlyList<(IDictionary Dictionary, object Key)> UnresolvedDictionaryValues => m_unresolvedValues;

        private static readonly HashSet<string> AllowedSystemTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "System.String",
            "System.Boolean",
            "System.Byte",
            "System.SByte",
            "System.Int16",
            "System.UInt16",
            "System.Int32",
            "System.UInt32",
            "System.Int64",
            "System.UInt64",
            "System.Single",
            "System.Double",
            "System.Decimal",
            "System.Char",
            "System.DateTime",
            "System.TimeSpan",
            "System.Guid",
            "System.Object",
            "System.Collections.Generic.Dictionary`2",
            "System.Collections.Generic.List`1",
            "System.Collections.Generic.HashSet`1",
            "System.Collections.Generic.KeyValuePair`2",
            "System.Collections.Generic.SortedDictionary`2",
            "System.Collections.Generic.SortedList`2",
            "System.Collections.Generic.OrdinalIgnoreCaseComparer",
            "System.Collections.Generic.OrdinalComparer",
            "System.OrdinalComparer",
            "System.CultureAwareComparer",
            "System.Tuple`2",
            "System.Tuple`3",
        };

        public SafeNrbfDeserializer(IEnumerable<Assembly> allowedPluginAssemblies)
        {
            m_allowedAssemblies = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
            foreach (var asm in allowedPluginAssemblies)
            {
                if (asm == null) continue;
                var name = asm.GetName().Name;
                if (!string.IsNullOrEmpty(name))
                    m_allowedAssemblies[name] = asm;
            }
        }

        public object Deserialize(Stream stream)
        {
            var root = NrbfDecoder.Decode(stream);
            object result = Materialize(root);

            // Invoke [OnDeserialized] and IDeserializationCallback after the entire object graph is materialized
            var ctx = new StreamingContext(StreamingContextStates.All);
            foreach (var obj in m_deserializedObjects)
                InvokeLifecycleCallbacks(obj, typeof(OnDeserializedAttribute), ctx);
            foreach (var obj in m_deserializedObjects)
                if (obj is IDeserializationCallback cb)
                    cb.OnDeserialization(null);

            return result;
        }

        private static void InvokeLifecycleCallbacks(object instance, Type attrType, StreamingContext ctx)
        {
            if (instance == null)
                return;
            var hierarchy = new List<Type>();
            for (Type t = instance.GetType(); t != null && t != typeof(object); t = t.BaseType)
                hierarchy.Add(t);
            // Match .NET serialization order: base class callbacks before derived class callbacks
            for (int i = hierarchy.Count - 1; i >= 0; i--)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                foreach (var mi in hierarchy[i].GetMethods(flags))
                {
                    if (!mi.IsDefined(attrType, inherit: false))
                        continue;
                    var parms = mi.GetParameters();
                    if (parms.Length == 1 && parms[0].ParameterType == typeof(StreamingContext))
                        mi.Invoke(instance, new object[] { ctx });
                }
            }
        }

        private object Materialize(SerializationRecord record)
        {
            if (record == null)
                return null;

            if (m_instances.TryGetValue(record.Id, out var existing))
                return existing;

            if (record is PrimitiveTypeRecord prim)
                return prim.Value;

            if (record is ArrayRecord arr)
                return MaterializeArray(arr);

            if (record is ClassRecord cls)
                return MaterializeClass(cls);

            return null;
        }

        private object MaterializeArray(ArrayRecord arr)
        {
            if (arr is SZArrayRecord<byte> byteArr)
            {
                var v = byteArr.GetArray();
                m_instances[arr.Id] = v;
                return v;
            }
            if (arr is SZArrayRecord<sbyte> sbyteArr) { var v = sbyteArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<short> shortArr) { var v = shortArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<ushort> ushortArr) { var v = ushortArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<int> intArr) { var v = intArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<uint> uintArr) { var v = uintArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<long> longArr) { var v = longArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<ulong> ulongArr) { var v = ulongArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<char> charArr) { var v = charArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<bool> boolArr) { var v = boolArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<float> floatArr) { var v = floatArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<double> doubleArr) { var v = doubleArr.GetArray(); m_instances[arr.Id] = v; return v; }
            if (arr is SZArrayRecord<string> strArr) { var v = strArr.GetArray(); m_instances[arr.Id] = v; return v; }

            if (arr is SZArrayRecord<SerializationRecord> recArr)
            {
                Type arrayType = ResolveType(arr.TypeName);
                Type elemType = arrayType?.GetElementType() ?? typeof(object);
                var raw = recArr.GetArray(allowNulls: true);
                Array result = Array.CreateInstance(elemType, raw.Length);
                m_instances[arr.Id] = result;
                for (int i = 0; i < raw.Length; i++)
                {
                    object val = UnwrapValue(raw[i], elemType);
                    result.SetValue(val, i);
                }
                return result;
            }

            {
                Type arrayType = ResolveType(arr.TypeName);
                Type elemType = arrayType?.GetElementType() ?? typeof(object);
                if (arrayType == null)
                    return null;
                int[] lengths = arr.Lengths.ToArray();
                Array result = Array.CreateInstance(elemType, lengths);
                m_instances[arr.Id] = result;
                var raw = arr.GetArray(arrayType, allowNulls: true);
                int[] indices = new int[lengths.Length];
                CopyMultiDim(raw, result, lengths, indices, 0, elemType);
                return result;
            }
        }

        private void CopyMultiDim(Array src, Array dst, int[] lengths, int[] indices, int dim, Type elemType)
        {
            for (int i = 0; i < lengths[dim]; i++)
            {
                indices[dim] = i;
                if (dim == lengths.Length - 1)
                {
                    object item = src.GetValue(indices);
                    dst.SetValue(UnwrapValue(item, elemType), indices);
                }
                else
                {
                    CopyMultiDim(src, dst, lengths, indices, dim + 1, elemType);
                }
            }
        }

        private object MaterializeClass(ClassRecord cls)
        {
            string fullName = cls.TypeName.FullName;

            // Special-case StringComparer variants serialized by .NET Framework
            if (fullName == "System.OrdinalComparer" || fullName == "System.Collections.Generic.OrdinalIgnoreCaseComparer")
            {
                bool ignoreCase = cls.HasMember("_ignoreCase") && Convert.ToBoolean(cls.GetRawValue("_ignoreCase"));
                var cmp = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                m_instances[cls.Id] = cmp;
                return cmp;
            }
            if (fullName == "System.CultureAwareComparer")
            {
                bool ignoreCase = cls.HasMember("_ignoreCase") && Convert.ToBoolean(cls.GetRawValue("_ignoreCase"));
                var cmp = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                m_instances[cls.Id] = cmp;
                return cmp;
            }

            // Generic Dictionary<K, V>
            if (fullName.StartsWith("System.Collections.Generic.Dictionary`2", StringComparison.Ordinal))
            {
                Type dictType = ResolveType(cls.TypeName);
                if (dictType == null) return null;
                Type[] args = dictType.GetGenericArguments();
                object comparer = cls.HasMember("Comparer") ? UnwrapValue(cls.GetRawValue("Comparer"), typeof(IEqualityComparer<>).MakeGenericType(args[0])) : null;
                IDictionary dict = comparer != null
                    ? (IDictionary)Activator.CreateInstance(dictType, comparer)
                    : (IDictionary)Activator.CreateInstance(dictType);
                m_instances[cls.Id] = dict;

                if (cls.HasMember("KeyValuePairs"))
                {
                    var kvpRec = cls.GetRawValue("KeyValuePairs") as SZArrayRecord<SerializationRecord>;
                    if (kvpRec != null)
                    {
                        var kvps = kvpRec.GetArray(allowNulls: true);
                        foreach (var item in kvps)
                        {
                            if (item is ClassRecord kvpCls)
                            {
                                object k = UnwrapValue(kvpCls.GetRawValue("key"), args[0]);
                                if (k == null) continue;
                                object raw = kvpCls.GetRawValue("value");
                                object v = UnwrapValue(raw, args[1]);
                                // A missing plugin class is different from an intentionally serialized null.
                                if (raw is ClassRecord && v == null)
                                    m_unresolvedValues.Add((dict, k));
                                dict[k] = v;
                            }
                        }
                    }
                }
                return dict;
            }

            // Generic List<T>
            if (fullName.StartsWith("System.Collections.Generic.List`1", StringComparison.Ordinal))
            {
                Type listType = ResolveType(cls.TypeName);
                if (listType == null) return null;
                Type elemType = listType.GetGenericArguments()[0];
                IList list = (IList)Activator.CreateInstance(listType);
                m_instances[cls.Id] = list;
                int size = cls.HasMember("_size") ? Convert.ToInt32(cls.GetRawValue("_size")) : 0;
                if (cls.HasMember("_items") && cls.GetRawValue("_items") is ArrayRecord itemsRec)
                {
                    var arrObj = MaterializeArray(itemsRec) as Array;
                    int count = Math.Min(size, arrObj?.Length ?? 0);
                    for (int i = 0; i < count; i++)
                        list.Add(ConvertToTarget(arrObj.GetValue(i), elemType));
                }
                return list;
            }

            // Generic HashSet<T>
            if (fullName.StartsWith("System.Collections.Generic.HashSet`1", StringComparison.Ordinal))
            {
                Type setType = ResolveType(cls.TypeName);
                if (setType == null) return null;
                Type elemType = setType.GetGenericArguments()[0];
                object comparer = cls.HasMember("Comparer") ? UnwrapValue(cls.GetRawValue("Comparer"), typeof(IEqualityComparer<>).MakeGenericType(elemType)) : null;
                object set = comparer != null
                    ? Activator.CreateInstance(setType, comparer)
                    : Activator.CreateInstance(setType);
                m_instances[cls.Id] = set;
                var addMethod = setType.GetMethod("Add", new[] { elemType });
                if (cls.HasMember("Elements") && cls.GetRawValue("Elements") is ArrayRecord elemRec)
                {
                    var arrObj = MaterializeArray(elemRec) as Array;
                    if (arrObj != null && addMethod != null)
                    {
                        for (int i = 0; i < arrObj.Length; i++)
                            addMethod.Invoke(set, new[] { ConvertToTarget(arrObj.GetValue(i), elemType) });
                    }
                }
                return set;
            }

            // Generic KeyValuePair<K, V>
            if (fullName.StartsWith("System.Collections.Generic.KeyValuePair`2", StringComparison.Ordinal))
            {
                Type kvpType = ResolveType(cls.TypeName);
                if (kvpType == null) return null;
                Type[] args = kvpType.GetGenericArguments();
                object k = UnwrapValue(cls.GetRawValue("key"), args[0]);
                object v = UnwrapValue(cls.GetRawValue("value"), args[1]);
                object kvp = Activator.CreateInstance(kvpType, k, v);
                m_instances[cls.Id] = kvp;
                return kvp;
            }

            // Generic Tuple<T1, T2> / Tuple<T1, T2, T3>
            if (fullName.StartsWith("System.Tuple`", StringComparison.Ordinal))
            {
                Type tupType = ResolveType(cls.TypeName);
                if (tupType == null) return null;
                Type[] args = tupType.GetGenericArguments();
                var ctorArgs = new object[args.Length];
                for (int i = 0; i < args.Length; i++)
                {
                    string member = $"m_Item{i + 1}";
                    ctorArgs[i] = cls.HasMember(member) ? UnwrapValue(cls.GetRawValue(member), args[i]) : null;
                }
                object tup = Activator.CreateInstance(tupType, ctorArgs);
                m_instances[cls.Id] = tup;
                return tup;
            }

            // General allowlisted class/struct/enum from GARbro assemblies
            Type targetType = ResolveType(cls.TypeName);
            if (targetType == null)
                return null;

            if (targetType.IsEnum)
            {
                object rawEnum = cls.HasMember("value__") ? cls.GetRawValue("value__") : 0;
                object enumVal = Enum.ToObject(targetType, rawEnum);
                m_instances[cls.Id] = enumVal;
                return enumVal;
            }

            object instance = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(targetType);
            m_instances[cls.Id] = instance;

            InvokeLifecycleCallbacks(instance, typeof(OnDeserializingAttribute), new StreamingContext(StreamingContextStates.All));

            // Populate fields walking the full inheritance hierarchy
            var allFields = GetAllInstanceFields(targetType);
            foreach (string memberName in cls.MemberNames)
            {
                FieldInfo fi = FindMatchingField(allFields, memberName);
                if (fi == null)
                    continue;
                object rawVal = cls.GetRawValue(memberName);
                object val = UnwrapValue(rawVal, fi.FieldType);
                fi.SetValue(instance, val);
            }

            m_deserializedObjects.Add(instance);
            return instance;
        }

        private static Dictionary<string, FieldInfo> GetAllInstanceFields(Type type)
        {
            var map = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
            for (Type cur = type; cur != null && cur != typeof(object); cur = cur.BaseType)
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                foreach (var fi in cur.GetFields(flags))
                {
                    if (!map.ContainsKey(fi.Name))
                        map[fi.Name] = fi;
                    string qualified = $"{cur.Name}+{fi.Name}";
                    if (!map.ContainsKey(qualified))
                        map[qualified] = fi;
                }
            }
            return map;
        }

        private static FieldInfo FindMatchingField(Dictionary<string, FieldInfo> fields, string memberName)
        {
            if (fields.TryGetValue(memberName, out var fi))
                return fi;
            int plus = memberName.LastIndexOf('+');
            if (plus >= 0 && fields.TryGetValue(memberName.Substring(plus + 1), out fi))
                return fi;
            return null;
        }

        private object UnwrapValue(object raw, Type targetType)
        {
            if (raw == null)
                return null;
            if (raw is SerializationRecord rec)
                raw = Materialize(rec);
            return ConvertToTarget(raw, targetType);
        }

        private static object ConvertToTarget(object val, Type targetType)
        {
            if (val == null || targetType == null || targetType == typeof(object))
                return val;
            Type underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (underlying.IsInstanceOfType(val))
                return val;
            if (underlying.IsEnum)
                return Enum.ToObject(underlying, val);
            if (val is IConvertible && typeof(IConvertible).IsAssignableFrom(underlying))
                return Convert.ChangeType(val, underlying);
            return val;
        }

        private Type ResolveType(System.Reflection.Metadata.TypeName typeName)
        {
            if (typeName == null)
                return null;

            string key = typeName.AssemblyQualifiedName;
            if (m_typeCache.TryGetValue(key, out var cached))
                return cached;

            Type resolved = ResolveTypeCore(typeName);
            m_typeCache[key] = resolved;
            return resolved;
        }

        private Type ResolveTypeCore(System.Reflection.Metadata.TypeName typeName)
        {
            if (typeName.IsArray)
            {
                var elem = ResolveType(typeName.GetElementType());
                if (elem == null) return null;
                return typeName.IsSZArray ? elem.MakeArrayType() : elem.MakeArrayType(typeName.GetArrayRank());
            }

            if (typeName.IsConstructedGenericType)
            {
                var genDef = ResolveType(typeName.GetGenericTypeDefinition());
                if (genDef == null) return null;
                var args = typeName.GetGenericArguments();
                var argTypes = new Type[args.Length];
                for (int i = 0; i < args.Length; i++)
                {
                    argTypes[i] = ResolveType(args[i]);
                    if (argTypes[i] == null) return null;
                }
                return genDef.MakeGenericType(argTypes);
            }

            string fullName = typeName.FullName;
            string asmName = typeName.AssemblyName?.Name;

            // Check allowlisted GARbro plugin assemblies first
            if (!string.IsNullOrEmpty(asmName) && m_allowedAssemblies.TryGetValue(asmName, out var pluginAsm))
            {
                var t = pluginAsm.GetType(fullName, throwOnError: false);
                if (t != null) return t;
            }

            // Fallback scan across allowlisted GARbro assemblies (handles moved types across GameRes/ArcFormats/ArcLegacy)
            foreach (var asm in m_allowedAssemblies.Values)
            {
                var t = asm.GetType(fullName, throwOnError: false);
                if (t != null) return t;
            }

            // Strictly allowlisted BCL primitives & collections only (never arbitrary System.* gadgets!)
            if (AllowedSystemTypes.Contains(fullName))
            {
                if (fullName == "System.OrdinalComparer" || fullName == "System.CultureAwareComparer")
                    return typeof(StringComparer);
                var t = typeof(object).Assembly.GetType(fullName, throwOnError: false)
                        ?? typeof(HashSet<>).Assembly.GetType(fullName, throwOnError: false);
                if (t != null) return t;
            }

            return null;
        }
    }
}
