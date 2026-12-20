using System.Text;
using System.Globalization;

namespace CarrierSelector;

// No operation handles, SIM records, paths, journal events or search terms
// enter either output. Only source labels and the visible comparison.
internal static class ComparisonText
{
    internal static string Cell(string text)
    {
        var b=new StringBuilder(text.Length);
        foreach(var c in text)
        {
            if(char.IsControl(c)||c is '\u2028' or '\u2029'){b.Append(' ');continue;}
            if(char.GetUnicodeCategory(c)==UnicodeCategory.Format)continue;
            b.Append(c);
        }
        var s=b.ToString().Trim();
        if(s.Length>0&&s[0] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠')return "'"+s;
        return s;
    }

    internal static string Format(string source,string left,string right,string status,
        string note,ComparisonGroup[] groups,bool table)
    {
        string Line(params string[] cells)=>string.Join('\t',cells.Select(Cell));
        List<string> lines=[];
        if(table)
        {
            lines.Add(Line("Источник","Раздел","Параметр",left,right));
            foreach(var group in groups)
                foreach(var field in group.Items)
                    lines.Add(Line(source,group.Title,field.Name,field.Left,field.Right));
        }
        else
        {
            lines.Add(Cell(source));
            lines.Add(Cell(left)+" → "+Cell(right));
            lines.Add(Cell(status));
            foreach(var group in groups)
            {
                lines.Add("");
                lines.Add(Cell(group.Title));
                foreach(var field in group.Items)
                {
                    var values=field.Changed?Cell(field.Left)+" → "+Cell(field.Right):
                        field.Left is "Нет данных" or "Не задан" or "Не указан" or "—" or ""
                            ?Cell(field.Left)+" (в обоих файлах)":Cell(field.Left)+" (одинаково)";
                    lines.Add("• "+Cell(field.Name)+" — "+values);
                }
            }
            lines.Add("");
            lines.Add(Cell(note));
        }
        return string.Join(Environment.NewLine,lines);
    }
}
