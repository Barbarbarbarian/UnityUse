using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace UcmdHarness
{
    /// <summary>
    /// Reflection-based canonical serializer for UCMD ASTs.
    /// Walks public instance properties/fields of AstNode-derived objects,
    /// recursing into child nodes and lists, producing a normalized text form
    /// suitable for structural diffing between the legacy and ANTLR parsers.
    /// </summary>
    internal static class AstSerializer
    {
        internal sealed class DiffException : Exception
        {
            public DiffException(string message) : base(message) { }
        }

        public static string Serialize(object? root)
        {
            var sb = new StringBuilder();
            WriteValue(sb, root, "root");
            return sb.ToString();
        }

        /// <summary>
        /// Serializes two ASTs and reports the first structural difference with a path.
        /// Returns null when identical.
        /// </summary>
        public static string? FindFirstDifference(object? legacy, object? antlr)
        {
            try
            {
                CompareValue(legacy, antlr, "$");
                return null;
            }
            catch (DiffException ex)
            {
                return ex.Message;
            }
        }

        private static void CompareValue(object? a, object? b, string path)
        {
            if (ReferenceEquals(a, b)) return;
            if (a is null || b is null)
            {
                if (a is null != b is null)
                    throw new DiffException($"{path}: null mismatch (legacy={FormatLeaf(a)} antlr={FormatLeaf(b)})");
                return;
            }

            var ta = a.GetType();
            var tb = b.GetType();
            if (ta != tb)
                throw new DiffException($"{path}: type mismatch (legacy={ta.Name} antlr={tb.Name})");

            if (IsLeaf(ta))
            {
                if (!LeafEquals(a, b))
                    throw new DiffException($"{path}: value mismatch (legacy={FormatLeaf(a)} antlr={FormatLeaf(b)})");
                return;
            }

            if (a is IList la && b is IList lb)
            {
                if (la.Count != lb.Count)
                    throw new DiffException($"{path}: count mismatch (legacy={la.Count} antlr={lb.Count})");
                for (int i = 0; i < la.Count; i++)
                    CompareValue(la[i], lb[i], $"{path}[{i}]");
                return;
            }

            if (ta.FullName != null && ta.FullName.StartsWith("System.ValueTuple", StringComparison.Ordinal))
            {
                var fields = ta.GetFields(BindingFlags.Public | BindingFlags.Instance);
                foreach (var f in fields)
                    CompareValue(f.GetValue(a), f.GetValue(b), $"{path}.{f.Name}");
                return;
            }

            // General object: compare public instance properties (with getters) and fields.
            foreach (var prop in ta.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
                CompareValue(prop.GetValue(a), prop.GetValue(b), $"{path}.{prop.Name}");
            }
            foreach (var field in ta.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                CompareValue(field.GetValue(a), field.GetValue(b), $"{path}.{field.Name}");
            }
        }

        private static bool IsLeaf(Type t)
        {
            return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal);
        }

        private static bool LeafEquals(object a, object b)
        {
            if (a is float fa && b is float fb) return fa.Equals(fb);
            if (a is double da && b is double db) return da.Equals(db);
            return a.Equals(b);
        }

        private static string FormatLeaf(object? v)
        {
            return v switch
            {
                null => "null",
                float f => f.ToString("R", CultureInfo.InvariantCulture),
                double d => d.ToString("R", CultureInfo.InvariantCulture),
                string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"",
                _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "?",
            };
        }

        private static void WriteValue(StringBuilder sb, object? value, string path)
        {
            if (value is null)
            {
                sb.AppendLine($"{path} = null");
                return;
            }
            var t = value.GetType();
            if (IsLeaf(t))
            {
                sb.AppendLine($"{path} = {t.Name}:{FormatLeaf(value)}");
                return;
            }
            if (value is IList list)
            {
                sb.AppendLine($"{path} = {t.Name}[{list.Count}]");
                for (int i = 0; i < list.Count; i++)
                    WriteValue(sb, list[i], $"{path}[{i}]");
                return;
            }
            if (t.FullName != null && t.FullName.StartsWith("System.ValueTuple", StringComparison.Ordinal))
            {
                foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                    WriteValue(sb, f.GetValue(value), $"{path}.{f.Name}");
                return;
            }
            sb.AppendLine($"{path} : {t.Name}");
            foreach (var prop in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead || prop.GetIndexParameters().Length > 0) continue;
                WriteValue(sb, prop.GetValue(value), $"{path}.{prop.Name}");
            }
            foreach (var field in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                WriteValue(sb, field.GetValue(value), $"{path}.{field.Name}");
            }
        }
    }
}
