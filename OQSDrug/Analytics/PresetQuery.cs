using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Npgsql;
using NpgsqlTypes;

namespace OQSDrug.Analytics
{
    internal sealed class DrugCategory
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string[] Prefixes = new string[0], Exclude = new string[0];
        public DrugCategory[] Children = new DrugCategory[0];
        public override string ToString() => Name;

        internal static DrugCategory[] Load()
        {
            try
            {
                var file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Analytics","Resources","drug_categories.json");
                var all = JsonConvert.DeserializeObject<DrugCategory[]>(File.ReadAllText(file),
                    new JsonSerializerSettings { MissingMemberHandling=MissingMemberHandling.Error, MaxDepth=8 });
                if (all.Length==0 || all.Select(x=>x.Id).Distinct().Count()!=all.Length ||
                    all.Any(x=>string.IsNullOrWhiteSpace(x.Id))) throw new FormatException();
                foreach (var item in all.Concat(all.SelectMany(x=>x.Children)))
                    if (string.IsNullOrWhiteSpace(item.Name) || item.Prefixes.Length==0 ||
                        item.Prefixes.Concat(item.Exclude).Any(p=>!ValidCode(p))) throw new FormatException();
                return all;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException ||
                                       ex is FormatException || ex is ArgumentException || ex is NullReferenceException)
            {
                throw new AnalyticsException("薬効分類ファイル drug_categories.json の配置・内容を確認してください。");
            }
        }

        internal static bool ValidCode(string value) =>
            value != null && Regex.IsMatch(value,@"\A[0-9A-Za-z]{1,12}\z");
    }

    internal enum GroupByDrug { Product, Ingredient, Classification, Institution, InstitutionDrug, Year, Fiscal, Month, MonthDrug, Generic, Subclass }

    internal sealed class PresetQuery
    {
        internal GroupByDrug Group;
        internal DrugCategory Category, Subcategory;
        internal string Start, End, Medicine, Yj, Hospital;
        internal int Own, Generic, Source;
        internal bool SplitUnits, RankPatients, ExactHospital;

        // SQLの構造は固定。条件・分類ファイルの値はすべて型付きパラメータにする。
        internal string Build(NpgsqlCommand cmd)
        {
            if (!Enum.IsDefined(typeof(GroupByDrug), Group) || Own < 0 || Own > 2 ||
                Generic < 0 || Generic > 3 || Source < 0 || Source > 3)
                throw new AnalyticsException("集計条件を選び直してください。");
            if (Medicine?.IndexOf('\0') >= 0 || Hospital?.IndexOf('\0') >= 0)
                throw new AnalyticsException("検索条件に使用できない文字が含まれています。");
            if (!ValidMonth(Start) || !ValidMonth(End) ||
                (!string.IsNullOrEmpty(End) && string.CompareOrdinal(Start,End)>0))
                throw new AnalyticsException("開始年月と終了年月を確認してください。");
            if (!string.IsNullOrEmpty(Yj) && !DrugCategory.ValidCode(Yj))
                throw new AnalyticsException("YJコードは半角英数字12文字以内で指定してください。");

            var where = new List<string>();
            void Match(string name, string value, string clause)
            {
                if (string.IsNullOrEmpty(value)) return;
                cmd.Parameters.AddWithValue(name,NpgsqlDbType.Text,value);
                where.Add(clause);
            }
            void CategoryMatch(DrugCategory category, string key)
            {
                if (category == null) return;
                void Codes(string name, string[] codes, bool exclude)
                {
                    if (codes.Length==0) throw new AnalyticsException("分類のYJコードが未設定です。");
                    var patterns = codes.Select(c=>c.ToUpperInvariant()+"%").ToArray();
                    cmd.Parameters.AddWithValue(name,NpgsqlDbType.Array|NpgsqlDbType.Text,patterns);
                    where.Add((exclude ? "NOT " : "")+"(upper(yj_code) LIKE ANY (@"+name+"))");
                }
                Codes(key,category.Prefixes,false);
                if (category.Exclude.Length>0) Codes(key+"_exclude",category.Exclude,true);
            }
            CategoryMatch(Category,"category");
            CategoryMatch(Subcategory,"subcategory");
            Match("startmonth",Start,"record_month >= @startmonth");
            Match("endmonth",End,"record_month <= @endmonth");
            Match("medicine",Medicine,"(strpos(lower(drug_name),lower(@medicine))>0 OR strpos(lower(ingredient_name),lower(@medicine))>0)");
            Match("hospital",Hospital,ExactHospital ? "institution_name = @hospital" : "(strpos(institution_name,@hospital)>0 OR strpos(institution_code,@hospital)>0)");
            Match("yj",Yj,"starts_with(upper(yj_code),upper(@yj))");
            if (Own==1) where.Add("prisorg <> 1");
            if (Own==2) where.Add("prisorg = 1");
            if (Generic!=0) where.Add(Generic==1 ? "is_generic IS FALSE" : Generic==2 ? "is_generic IS TRUE" : "is_generic IS NULL");
            if (Source!=0)
            {
                cmd.Parameters.AddWithValue("source",Source);
                where.Add("source=@source");
            }
            var keys = new List<string>();
            var labels = new List<string>();
            void Dimension(string expression, string title)
            {
                keys.Add(expression);
                labels.Add(expression+" AS \""+title+"\"");
            }
            if (Group==GroupByDrug.Institution || Group==GroupByDrug.InstitutionDrug)
            {
                where.Add("institution_code IS NOT NULL");
                Dimension("institution_code","処方元コード");
                labels.Add("min(nullif(institution_name,'')) AS \"処方元\"");
            }
            if (Group==GroupByDrug.Month || Group==GroupByDrug.MonthDrug)
                Dimension("record_month","年月");
            switch (Group)
            {
                case GroupByDrug.Product:
                case GroupByDrug.InstitutionDrug:
                case GroupByDrug.MonthDrug:
                    Dimension("coalesce(yj_code,'未登録 '||coalesce(drug_code,''))","YJコード");
                    labels.Add("min(nullif(drug_name,'')) AS \"薬剤名（代表）\"");
                    break;
                case GroupByDrug.Ingredient:
                    Dimension("coalesce(yj7,'未登録 '||coalesce(drug_code,''))","YJ7");
                    labels.Add("coalesce(min(nullif(ingredient_name,'')),min(drug_name)) AS \"成分名（代表）\"");
                    break;
                case GroupByDrug.Classification: Dimension("coalesce(yj3,'未登録')","薬効分類（3桁）"); break;
                case GroupByDrug.Subclass: Dimension("coalesce(yj4,'未登録')","薬効小分類（4桁）"); break;
                case GroupByDrug.Year: Dimension("record_year","年"); break;
                case GroupByDrug.Fiscal: Dimension("fiscal_year","年度"); break;
                case GroupByDrug.Generic:
                    Dimension("CASE WHEN is_generic THEN '後発品' WHEN NOT is_generic THEN '先発品' ELSE '不明' END","先発・後発");
                    break;
                case GroupByDrug.Institution:
                case GroupByDrug.Month: break;
                default: throw new AnalyticsException("集計単位を選択してください。");
            }
            if (SplitUnits) Dimension("unit","単位");
            string order = RankPatients ? "count(DISTINCT patient_key) DESC, count(*) DESC" : "count(*) DESC";
            bool chronological = Group==GroupByDrug.Year || Group==GroupByDrug.Fiscal ||
                                 Group==GroupByDrug.Month || Group==GroupByDrug.MonthDrug;
            return "SELECT "+string.Join(", ",labels)+@",
                count(*) AS ""薬歴件数"", count(DISTINCT patient_key) AS ""患者数"",
                round(100.0*count(*)/sum(count(*)) OVER (),2) AS ""構成比(%)"",
                count(*) FILTER (WHERE is_generic IS FALSE) AS ""先発件数"",
                count(*) FILTER (WHERE is_generic IS TRUE) AS ""後発件数"",
                count(*) FILTER (WHERE is_generic IS NULL) AS ""区分不明"",
                round(100.0*count(*) FILTER (WHERE is_generic)/nullif(count(is_generic),0),2) AS ""後発割合(%)"",
                count(*) FILTER (WHERE yj_code IS NULL) AS ""YJ未登録""" +
                (SplitUnits ? @", CASE WHEN unit IS NOT NULL THEN sum(total_quantity) END AS ""処方数量""" : "") +
                " FROM analytics.v_drug_analytics" + (where.Count==0 ? "" : " WHERE "+string.Join(" AND ",where))+
                " GROUP BY "+string.Join(", ",keys)+" ORDER BY "+(chronological ? "1, " : "")+order+", "+string.Join(", ",keys);
        }

        private static bool ValidMonth(string value) => string.IsNullOrEmpty(value) ||
            DateTime.TryParseExact(value,"yyyyMM",CultureInfo.InvariantCulture,DateTimeStyles.None,out _);
    }
}
