using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace OQSDrug.Analytics
{
    // PostgreSQL SELECT の限定文法。入力文字列をそのまま実行せず、解析した構文から再生成する。
    internal sealed class SqlValidationService
    {
        private static readonly Regex Token = new Regex(
            @"\G(?:[ \t\r\n]+|[a-zA-Z_][a-zA-Z_0-9]*|[0-9]+(?:\.[0-9]+)?|'(?:''|[^'\\\x00-\x1f])*'|""[^""\\\x00-\x1f]+""|<>|!=|>=|<=|[(),.*=<>+/%;-])",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        private static readonly HashSet<string> Functions = new HashSet<string>(
            "count sum avg min max round abs coalesce nullif left right length lower upper row_number rank dense_rank".Split(' '));
        private readonly HashSet<string> sources = new HashSet<string>();
        private readonly List<string> tokens = new List<string>();
        private readonly List<string> output = new List<string>();
        private int pos, depth;
        private string Current => pos < tokens.Count ? tokens[pos] : "";
        private Exception Invalid() => new FormatException($"SQLの項目 {pos + 1} 付近に未対応の構文があります。");

        internal static string Compile(string sql)
        {
            if (string.IsNullOrWhiteSpace(sql) || sql.Length > 16000)
                throw new FormatException("SQLは1～16,000文字で入力してください。");
            var parser = new SqlValidationService();
            for (int i = 0; i < sql.Length;)
            {
                var match = Token.Match(sql, i);
                if (!match.Success || parser.tokens.Count >= 2048) throw parser.Invalid();
                string value = match.Value;
                if (!char.IsWhiteSpace(value[0]))
                    parser.tokens.Add(value[0] == '\'' || value[0] == '"' ? value : value.ToLowerInvariant());
                i += value.Length;
            }
            parser.Query();
            if (parser.Current == ";") parser.pos++;
            if (parser.Current != "") throw parser.Invalid();
            return string.Join(" ", parser.output);
        }

        private bool Take(params string[] choices)
        {
            if (Array.IndexOf(choices, Current) < 0) return false;
            output.Add(tokens[pos++]);
            return true;
        }

        private void Need(string word)
        {
            if (!Take(word)) throw Invalid();
        }

        private string Identifier()
        {
            var name = Current;
            if (name.Length == 0 || !(name[0] == '"' || name[0] == '_' || char.IsLetter(name[0])))
                throw Invalid();
            if (name[0] != '"') name = "\"" + name + "\"";
            if (System.Text.Encoding.UTF8.GetByteCount(name) > 65) throw Invalid();
            output.Add(name);
            pos++;
            return name;
        }

        private void Query()
        {
            if (Take("with"))
            {
                do
                {
                    string name = Identifier();
                    Need("as"); Need("("); Select(); Need(")");
                    if (!sources.Add(name)) throw Invalid();
                } while (Take(","));
            }
            Select();
        }

        private void Select()
        {
            Need("select");
            Take("distinct");
            do
            {
                if (!Take("*")) Expression();
                if (Take("as")) Identifier();
            } while (Take(","));
            Need("from");
            if (Take("analytics"))
            {
                Need("."); Need("v_drug_analytics");
            }
            else if (!sources.Contains(Identifier())) throw Invalid();
            if (Take("as")) Identifier();
            if (Take("where")) Expression();
            if (Take("group")) { Need("by"); Expressions(); }
            if (Take("having")) Expression();
            Order();
            if (Take("limit"))
            {
                int limit;
                if (!int.TryParse(Current, out limit) || limit < 0) throw Invalid();
                output.Add(tokens[pos++]);
            }
        }

        private void Expressions()
        {
            do { Expression(); } while (Take(","));
        }

        private void Order()
        {
            if (!Take("order")) return;
            Need("by");
            do
            {
                Expression();
                Take("asc", "desc");
                if (Take("nulls") && !Take("first", "last")) throw Invalid();
            } while (Take(","));
        }

        private void Expression()
        {
            if (++depth > 32) throw Invalid();
            do
            {
                Take("not");
                Take("-", "+");
                if (Take("(")) { Expression(); Need(")"); }
                else if (Current.Length > 0 && (Current[0] == '\'' || char.IsDigit(Current[0])))
                    output.Add(tokens[pos++]);
                else if (!Take("null", "true", "false"))
                {
                    if (pos + 1 < tokens.Count && tokens[pos + 1] == "(")
                        Function();
                    else
                    {
                        Identifier();
                        if (Take(".")) Identifier();
                    }
                }
                if (Take("is"))
                {
                    Take("not");
                    if (!Take("null", "true", "false")) throw Invalid();
                }
                if (Take("in")) { Need("("); Expressions(); Need(")"); }
            } while (Take("+", "-", "*", "/", "%", "=", "<", ">", "<=", ">=", "<>", "!=", "like", "ilike", "and", "or", "between"));
            depth--;
        }

        private void Function()
        {
            if (!Functions.Contains(Current)) throw Invalid();
            output.Add(tokens[pos++]);
            Need("(");
            if (!Take(")"))
            {
                Take("distinct");
                if (!Take("*")) Expressions();
                Need(")");
            }
            if (Take("filter")) { Need("("); Need("where"); Expression(); Need(")"); }
            if (Take("over"))
            {
                Need("(");
                if (Take("partition")) { Need("by"); Expressions(); }
                Order();
                Need(")");
            }
        }
    }
}
