using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace OQSDrug.Analytics
{
    internal sealed class DrugSearchPanel : UserControl
    {
        private readonly ComboBox preset = List(248,"条件を指定して集計"),
            category = List(218,"全薬剤"), sub = List(265,"すべて"),
            group = List(184,"製品別（YJ12）","成分別（YJ7）","薬効分類別（3桁）","医療機関別","医療機関・薬剤別","年別","年度別（4月開始）","月別","年月・薬剤別","先発・後発別","薬効小分類別（4桁）"),
            own = List(116,"すべて","自院除外","自院のみ"),
            generic = List(110,"すべて","先発品","後発品","区分不明"),
            source = List(115,"すべて","レセプト","調剤情報","処方情報"),
            ranking = List(112,"件数順","患者数順");
        private readonly TextBox name = new TextBox {Width=218,MaxLength=128},
            yj = new TextBox {Width=130,MaxLength=12};
        private readonly ComboBox institution = new ComboBox {
            Width=198, DropDownWidth=440, MaxLength=128, DropDownStyle=ComboBoxStyle.DropDown
        };
        private readonly CheckBox units = new CheckBox {Text="単位別に数量を表示",AutoSize=true,Margin=new Padding(10,6,0,0)};
        private readonly DateTimePicker start = Month(), end = Month();
        private readonly Label note = new Label {AutoSize=true, ForeColor=Color.DarkSlateGray, Padding=new Padding(4)};
        private readonly DrugCategory[] categories;
        private readonly string[] ids = { "", "antibacterial","antibacterial","antibacterial","antibacterial",
            "diabetes","diabetes","bp","lipid","","","" };
        private readonly GroupByDrug[] groups = { GroupByDrug.Product,GroupByDrug.Ingredient,GroupByDrug.Institution,
            GroupByDrug.Fiscal,GroupByDrug.Month,GroupByDrug.Ingredient,GroupByDrug.Fiscal,GroupByDrug.Ingredient,
            GroupByDrug.Ingredient,GroupByDrug.Product,GroupByDrug.Generic,GroupByDrug.Institution };
        private bool changing;
        internal event Action Changed;

        private static ComboBox List(int width, params string[] items)
        {
            var box = new ComboBox { Width=width,DropDownStyle=ComboBoxStyle.DropDownList,IntegralHeight=false,DropDownHeight=310 };
            box.Items.AddRange(items);
            box.SelectedIndex=0;
            return box;
        }

        private static DateTimePicker Month() => new DateTimePicker { Format=DateTimePickerFormat.Custom,
            CustomFormat="yyyy年 MM月",ShowUpDown=true,ShowCheckBox=true,Width=155,Checked=false };

        private static FlowLayoutPanel Line(params object[] items)
        {
            var line = new FlowLayoutPanel { AutoSize=true, WrapContents=false, Margin=Padding.Empty };
            foreach (var item in items)
                line.Controls.Add(item as Control ?? new Label { Text=(string)item,AutoSize=true,Margin=new Padding(9,7,2,0) });
            return line;
        }

        internal DrugSearchPanel()
        {
            Dock=DockStyle.Fill;
            AutoScroll=true;
            categories = DrugCategory.Load();
            category.Items.AddRange(categories);
            preset.Items.AddRange(new[] { "抗菌薬・成分ランキング","抗菌薬・医療機関ランキング","抗菌薬・年度推移",
                "抗菌薬・月別推移","糖尿病薬・成分ランキング","糖尿病薬・年度推移","降圧薬・成分ランキング",
                "脂質異常症治療薬・成分ランキング","全薬剤・製品ランキング","先発品・後発品の使用状況","医療機関別の薬歴件数" });
            start.Value=DateTime.Today.AddMonths(-11);
            start.Checked=false;
            own.SelectedIndex=Properties.Settings.Default.OmitMyOrg ? 1 : 0;
            var reset = new Button { Text="条件クリア",AutoSize=true };
            var stack = new FlowLayoutPanel { AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                FlowDirection=FlowDirection.TopDown,WrapContents=false };
            stack.Controls.AddRange(new Control[] {
                Line("定型集計",preset,"集計単位",group,ranking,units,reset),
                Line("薬効分類",category,"小分類",sub,"YJ前方一致",yj),
                Line("対象年月",start,"～",end,"処方元",own,"区分",generic,"情報源",source),
                Line("薬剤名・成分名",name,"医療機関名・コード",institution,"年月はチェックした範囲だけ指定"),
                note });
            Controls.Add(stack);
            reset.Click += (s,e) => {
                preset.SelectedIndex=0;
                category.SelectedIndex=group.SelectedIndex=ranking.SelectedIndex=generic.SelectedIndex=source.SelectedIndex=0;
                own.SelectedIndex=Properties.Settings.Default.OmitMyOrg ? 1 : 0;
                start.Checked=end.Checked=units.Checked=false;
                name.Clear(); yj.Clear(); institution.SelectedIndex=-1; institution.Text="";
                UpdateNote();
            };
            preset.SelectedIndexChanged += (s,e) => {
                int index=preset.SelectedIndex;
                if (index<=0) return;
                var item=categories.FirstOrDefault(c=>c.Id==ids[index]);
                if (item==null && ids[index]!="")
                {
                    preset.SelectedIndex=0;
                    MessageBox.Show(this,"定型集計に必要な薬効分類がありません。分類ファイルを確認してください。");
                    return;
                }
                changing=true;
                category.SelectedIndex=item==null ? 0 : Array.IndexOf(categories,item)+1;
                sub.SelectedIndex=0;
                group.SelectedIndex=(int)groups[index];
                ranking.SelectedIndex=0;
                changing=false;
                UpdateNote(false);
            };
            category.SelectedIndexChanged += (s,e) => {
                sub.Items.Clear(); sub.Items.Add("すべて");
                if (category.SelectedItem is DrugCategory item) sub.Items.AddRange(item.Children);
                sub.SelectedIndex=0;
                sub.Enabled=sub.Items.Count>1;
                UpdateNote();
            };
            sub.Enabled=false;
            sub.SelectedIndexChanged += (s,e) => UpdateNote();
            group.SelectedIndexChanged += (s,e) => UpdateNote();
            foreach (var box in new[] { own,generic,source,ranking }) box.SelectedIndexChanged += (s,e)=>Changed?.Invoke();
            foreach (var box in new Control[] { name,yj,institution }) box.TextChanged += (s,e)=>Changed?.Invoke();
            start.ValueChanged += (s,e)=>Changed?.Invoke();
            end.ValueChanged += (s,e)=>Changed?.Invoke();
            units.CheckedChanged += (s,e)=>Changed?.Invoke();
            UpdateNote();
        }

        internal void SetInstitutions(string[] names)
        {
            string text = institution.Text;
            bool selected = institution.SelectedIndex >= 0;
            institution.BeginUpdate();
            try
            {
                institution.Items.Clear();
                institution.Items.AddRange(names);
                if (selected) institution.SelectedItem = text;
                if (institution.SelectedIndex < 0) institution.Text = text;
            }
            finally { institution.EndUpdate(); }
        }

        private void UpdateNote(bool manual=true)
        {
            if (changing) return;
            if (manual) preset.SelectedIndex=0;
            var main = category.SelectedItem as DrugCategory;
            var selected = sub.SelectedItem as DrugCategory ?? main;
            note.Text = selected==null ? "全薬剤（YJ未登録を含む）" :
                "暫定分類　YJ先頭 " + string.Join(" / ",selected.Prefixes) +
                (main.Exclude.Length>0 ? "　除外 " + string.Join(" / ",main.Exclude) : "");
            note.Text += CanExpand ? "　　結果の行をダブルクリックすると内訳を検索します。" :
                "　　後発割合は区分不明を除く薬歴件数ベースです。";
            Changed?.Invoke();
        }

        private bool CanExpand => group.SelectedIndex==(int)GroupByDrug.Classification ||
            group.SelectedIndex==(int)GroupByDrug.Subclass || group.SelectedIndex==(int)GroupByDrug.Ingredient;

        internal bool Expand(string code)
        {
            if (!CanExpand || !DrugCategory.ValidCode(code)) return false;
            if (yj.Text.Trim().Length < code.Length) yj.Text=code;
            var current=(GroupByDrug)group.SelectedIndex;
            group.SelectedIndex=(int)(current==GroupByDrug.Classification ? GroupByDrug.Subclass :
                current==GroupByDrug.Subclass ? GroupByDrug.Ingredient : GroupByDrug.Product);
            return true;
        }

        internal PresetQuery Read() => new PresetQuery {
            Category=category.SelectedItem as DrugCategory, Subcategory=sub.SelectedItem as DrugCategory,
            Group=(GroupByDrug)group.SelectedIndex, RankPatients=ranking.SelectedIndex==1, SplitUnits=units.Checked,
            Medicine=name.Text.Trim(), Yj=yj.Text.Trim(), Hospital=institution.Text.Trim(), ExactHospital=institution.SelectedItem as string == institution.Text,
            Own=own.SelectedIndex, Source=source.SelectedIndex, Generic=generic.SelectedIndex,
            Start=start.Checked ? start.Value.ToString("yyyyMM",CultureInfo.InvariantCulture) : null,
            End=end.Checked ? end.Value.ToString("yyyyMM",CultureInfo.InvariantCulture) : null
        };
    }
}
