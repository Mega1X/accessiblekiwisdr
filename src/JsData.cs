// A forgiving parser for the JavaScript data files the receiver directories
// publish ("var kiwisdr_com = [ ... ];"). They are nearly JSON, but some have
// trailing commas, single-quoted strings, unquoted keys or comments.
// Objects become Dictionary<string, object>, arrays List<object>, numbers double.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace KiwiAccessible
{
    static class JsData
    {
        // Find "var <name> =" (or the first '[' after <name>) and parse the value after it.
        public static object ParseVariable(string text, string name)
        {
            int at = text.IndexOf(name, StringComparison.Ordinal);
            if (at < 0) throw new FormatException($"\"{name}\" not found");
            int eq = text.IndexOf('=', at);
            if (eq < 0) throw new FormatException($"no value for \"{name}\"");
            int pos = eq + 1;
            return new Reader(text, pos).Value();
        }

        public static object Parse(string text) => new Reader(text, 0).Value();

        class Reader
        {
            readonly string s;
            int i;

            public Reader(string s, int i) { this.s = s; this.i = i; }

            void Skip()
            {
                while (i < s.Length)
                {
                    char c = s[i];
                    if (char.IsWhiteSpace(c) || c == '﻿') { i++; continue; }
                    if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
                    {
                        while (i < s.Length && s[i] != '\n') i++;
                        continue;
                    }
                    if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
                    {
                        int end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                        i = end < 0 ? s.Length : end + 2;
                        continue;
                    }
                    break;
                }
            }

            Exception Error(string what) => new FormatException($"{what} at character {i}");

            public object Value()
            {
                Skip();
                if (i >= s.Length) throw Error("unexpected end");
                char c = s[i];
                if (c == '{') return Obj();
                if (c == '[') return Arr();
                if (c == '"' || c == '\'') return Str();
                if (c == '-' || c == '+' || c == '.' || char.IsDigit(c)) return Number();
                var word = Word();
                switch (word)
                {
                    case "true": return true;
                    case "false": return false;
                    case "null": case "undefined": return null;
                }
                throw Error("unexpected \"" + word + "\"");
            }

            string Word()
            {
                int start = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_' || s[i] == '$')) i++;
                if (i == start) throw Error("unexpected character '" + s[i] + "'");
                return s.Substring(start, i - start);
            }

            object Number()
            {
                int start = i;
                i++;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.' || s[i] == 'e' || s[i] == 'E' || s[i] == '-' || s[i] == '+')) i++;
                var t = s.Substring(start, i - start);
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
                throw Error("bad number " + t);
            }

            string Str()
            {
                char q = s[i++];
                var sb = new StringBuilder();
                while (i < s.Length)
                {
                    char c = s[i++];
                    if (c == q) return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    if (i >= s.Length) break;
                    char e = s[i++];
                    switch (e)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u':
                            if (i + 4 <= s.Length && int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var u))
                            { sb.Append((char)u); i += 4; }
                            else sb.Append('u');
                            break;
                        case '\r': case '\n': break;   // line continuation
                        default: sb.Append(e); break;
                    }
                }
                throw Error("unterminated string");
            }

            Dictionary<string, object> Obj()
            {
                i++;
                var d = new Dictionary<string, object>();
                while (true)
                {
                    Skip();
                    if (i >= s.Length) throw Error("unterminated object");
                    if (s[i] == '}') { i++; return d; }
                    string key = s[i] == '"' || s[i] == '\'' ? Str() : Word();
                    Skip();
                    if (i >= s.Length || s[i] != ':') throw Error("expected ':'");
                    i++;
                    d[key] = Value();
                    Skip();
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    Skip();
                    if (i < s.Length && s[i] == '}') { i++; return d; }
                    throw Error("expected ',' or '}'");
                }
            }

            List<object> Arr()
            {
                i++;
                var a = new List<object>();
                while (true)
                {
                    Skip();
                    if (i >= s.Length) throw Error("unterminated array");
                    if (s[i] == ']') { i++; return a; }
                    if (s[i] == ',') { i++; continue; }   // holes and trailing commas
                    a.Add(Value());
                    Skip();
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    Skip();
                    if (i < s.Length && s[i] == ']') { i++; return a; }
                    throw Error("expected ',' or ']'");
                }
            }
        }
    }
}
