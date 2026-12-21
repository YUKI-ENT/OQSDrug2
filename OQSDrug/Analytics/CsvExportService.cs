using System;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace OQSDrug.Analytics
{
    internal static class CsvExportService
    {
        private static string Field(object value)
        {
            var text = Convert.ToString(value, CultureInfo.InvariantCulture);
            if (value is string)
            {
                string start = text.TrimStart().Normalize(NormalizationForm.FormKC).TrimStart();
                if (start.Length != 0 && "=+-@".IndexOf(start[0]) >= 0) text = "'" + text;
            }
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        internal static void Write(string path, DataView rows)
        {
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            {
                writer.WriteLine(string.Join(",", rows.Table.Columns.Cast<DataColumn>().Select(c => Field(c.ColumnName))));
                foreach (DataRowView row in rows)
                    writer.WriteLine(string.Join(",", row.Row.ItemArray.Select(Field)));
            }
        }
    }
}
