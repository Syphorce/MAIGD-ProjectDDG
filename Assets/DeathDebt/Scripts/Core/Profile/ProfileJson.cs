using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeathDebt.Core.Profile
{
    /// <summary>Hand-written JSON codec for ProfileData (Core may not use System.Text.Json or UnityEngine.JsonUtility).</summary>
    public static class ProfileJson
    {
        static string N(long v) { return v.ToString(CultureInfo.InvariantCulture); }
        static string B(bool v) { return v ? "true" : "false"; }

        public static string Serialize(ProfileData d)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"schemaVersion\": ").Append(N(d.schemaVersion)).Append(",\n");
            sb.Append("  \"debt\": ").Append(N(d.debt)).Append(",\n");
            sb.Append("  \"wallet\": ").Append(N(d.wallet)).Append(",\n");
            sb.Append("  \"finalUnlocked\": ").Append(B(d.finalUnlocked)).Append(",\n");
            sb.Append("  \"finaleWon\": ").Append(B(d.finaleWon)).Append(",\n");
            sb.Append("  \"movementSpeedTier\": ").Append(N(d.movementSpeedTier)).Append(",\n");
            sb.Append("  \"maxHealthTier\": ").Append(N(d.maxHealthTier)).Append(",\n");
            sb.Append("  \"luckTier\": ").Append(N(d.luckTier)).Append(",\n");
            WriteArray(sb, "ownedContracts", d.ownedContracts, true);
            WriteArray(sb, "appliedTransactionIds", d.appliedTransactionIds, true);
            WriteArray(sb, "narrativeSeen", d.narrativeSeen, false);
            sb.Append("}\n");
            return sb.ToString();
        }

        static void WriteArray(StringBuilder sb, string name, List<string> items, bool comma)
        {
            sb.Append("  \"").Append(name).Append("\": [");
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                WriteString(sb, items[i]);
            }
            sb.Append(comma ? "],\n" : "]\n");
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        /// <summary>False with a reason on malformed JSON, wrong types, negative money, or a schema newer than this build.</summary>
        public static bool TryParse(string json, out ProfileData data, out string error)
        {
            data = null;
            error = null;
            try
            {
                var root = new Reader(json).ReadDocument() as Dictionary<string, object>;
                if (root == null) { error = "root is not an object"; return false; }
                var d = new ProfileData();
                d.schemaVersion = checked((int)Req(root, "schemaVersion"));
                if (d.schemaVersion > ProfileData.CurrentSchemaVersion || d.schemaVersion < 1)
                { error = "unsupported schemaVersion " + d.schemaVersion; return false; }
                d.debt = Req(root, "debt");
                d.wallet = Req(root, "wallet");
                if (d.debt < 0 || d.wallet < 0) { error = "negative money"; return false; }
                d.finalUnlocked = Flag(root, "finalUnlocked");
                d.finaleWon = Flag(root, "finaleWon");
                d.movementSpeedTier = checked((int)Opt(root, "movementSpeedTier"));
                d.maxHealthTier = checked((int)Opt(root, "maxHealthTier"));
                d.luckTier = checked((int)Opt(root, "luckTier"));
                if (d.movementSpeedTier < 0 || d.maxHealthTier < 0 || d.luckTier < 0) { error = "negative upgrade tier"; return false; }
                d.ownedContracts = Strings(root, "ownedContracts");
                d.appliedTransactionIds = Strings(root, "appliedTransactionIds");
                d.narrativeSeen = Strings(root, "narrativeSeen");
                data = d;
                return true;
            }
            catch (Exception e)
            {
                if (e is FormatException || e is InvalidCastException || e is OverflowException || e is KeyNotFoundException)
                {
                    error = e.Message;
                    return false;
                }
                throw;
            }
        }

        // A JSON null where a value is expected is malformed data (quarantined by the store), never a crash.
        static object NotNull(object v, string k)
        {
            if (v == null) throw new FormatException(k + " is null");
            return v;
        }

        static long Req(Dictionary<string, object> o, string k)
        {
            object v;
            if (!o.TryGetValue(k, out v)) throw new KeyNotFoundException("missing " + k);
            return (long)NotNull(v, k);
        }

        static long Opt(Dictionary<string, object> o, string k)
        {
            object v;
            return o.TryGetValue(k, out v) ? (long)NotNull(v, k) : 0;
        }

        static bool Flag(Dictionary<string, object> o, string k)
        {
            object v;
            return o.TryGetValue(k, out v) && (bool)NotNull(v, k);
        }

        static List<string> Strings(Dictionary<string, object> o, string k)
        {
            var r = new List<string>();
            object v;
            if (!o.TryGetValue(k, out v)) return r;
            foreach (var item in (List<object>)NotNull(v, k)) r.Add((string)NotNull(item, k + " item"));
            return r;
        }

        sealed class Reader
        {
            readonly string s;
            int p;

            public Reader(string text)
            {
                if (text == null) throw new FormatException("null text");
                s = text;
            }

            public object ReadDocument()
            {
                var v = ReadValue();
                Ws();
                if (p != s.Length) throw new FormatException("trailing characters");
                return v;
            }

            void Ws() { while (p < s.Length && char.IsWhiteSpace(s[p])) p++; }

            char Peek()
            {
                Ws();
                if (p >= s.Length) throw new FormatException("unexpected end");
                return s[p];
            }

            void Expect(char c)
            {
                if (Peek() != c) throw new FormatException("expected " + c + " at " + p);
                p++;
            }

            object ReadValue()
            {
                char c = Peek();
                if (c == '{') return ReadObject();
                if (c == '[') return ReadArray();
                if (c == '"') return ReadString();
                if (Match("true")) return true;
                if (Match("false")) return false;
                if (Match("null")) return null;
                return ReadNumber();
            }

            bool Match(string word)
            {
                if (string.CompareOrdinal(s, p, word, 0, word.Length) != 0) return false;
                p += word.Length;
                return true;
            }

            Dictionary<string, object> ReadObject()
            {
                var o = new Dictionary<string, object>();
                Expect('{');
                if (Peek() == '}') { p++; return o; }
                while (true)
                {
                    if (Peek() != '"') throw new FormatException("expected key at " + p);
                    string k = ReadString();
                    Expect(':');
                    o[k] = ReadValue();
                    char c = Peek();
                    p++;
                    if (c == '}') return o;
                    if (c != ',') throw new FormatException("expected comma or close brace at " + (p - 1));
                }
            }

            List<object> ReadArray()
            {
                var a = new List<object>();
                Expect('[');
                if (Peek() == ']') { p++; return a; }
                while (true)
                {
                    a.Add(ReadValue());
                    char c = Peek();
                    p++;
                    if (c == ']') return a;
                    if (c != ',') throw new FormatException("expected comma or close bracket at " + (p - 1));
                }
            }

            string ReadString()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    if (p >= s.Length) throw new FormatException("unterminated string");
                    char c = s[p++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (p >= s.Length) throw new FormatException("bad escape");
                    char e = s[p++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (p + 4 > s.Length) throw new FormatException("bad unicode escape");
                            sb.Append((char)int.Parse(s.Substring(p, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            p += 4;
                            break;
                        default: throw new FormatException("bad escape " + e);
                    }
                }
            }

            // Profile data holds integers only.
            object ReadNumber()
            {
                int start = p;
                if (p < s.Length && s[p] == '-') p++;
                while (p < s.Length && s[p] >= '0' && s[p] <= '9') p++;
                if (p == start) throw new FormatException("unexpected character at " + p);
                return long.Parse(s.Substring(start, p - start), CultureInfo.InvariantCulture);
            }
        }
    }
}
