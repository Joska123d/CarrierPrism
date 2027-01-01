using System.Text;
using System.Globalization;

namespace CarrierSelector;

// No operation handles, SIM records, paths, journal events or search terms
// enter either output. Only source labels and the visible comparison.
internal static class ComparisonText
{
    // Unknown parameters can arrive from future catalogs. The visible table
    // may include those fields, but a paste should not forward private values.
    static bool PersonalLabel(string key)
    {
        string name=new string(key.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return name.TrimEnd('1','2') is "imei" or "meid" or "imsi" or "iccid" or "udid" or "eid" or "msisdn" or
            "subscriberid" or "serial" or "serialnumber" or "deviceserialnumber" or "simid" or "subscriberidentity" or
            "uniquedeviceid" or "deviceid" or "devicename" or "hostname" or "username" or "appleid" or
            "wifiaddress" or "macaddress" or "email" or "ssid" or "wifissid" or "phonenumber" or "phone" or
            "authorization" or "bearer" or "password" or "passcode" or "secret" or "activationcode" or
            "apikey" or "token" or "sessionid" or "sessiontoken" or "accesstoken" or "refreshtoken" or
            "телефон" or "номертелефона" or "пароль" or "серийныйномер" or "кодактивации";
    }

    internal static string Value(string key,string text)=>PersonalLabel(key)?"Скрыто":Cell(text);

    static bool PrivateText(string text)
    {
        if(text.Contains(":\\")||text.Contains(@"\\")||text.Contains("://")||text.Contains("/Users/",StringComparison.OrdinalIgnoreCase)||
           text.Contains("/home/")||text.Contains("%USERPROFILE%",StringComparison.OrdinalIgnoreCase)||
           text.Contains("LPA:",StringComparison.OrdinalIgnoreCase)||text.Contains("Bearer ",StringComparison.OrdinalIgnoreCase)||
           text.Contains("Basic ",StringComparison.OrdinalIgnoreCase)||text.IndexOf('@')>0&&text.Contains('.'))return true;
        int run=0,start=0;
        for(int i=0;i<text.Length;i++)
        {
            char c=text[i];
            if(c is '=' or ':' or '＝' or '：')
            {
                if(PersonalLabel(text[start..i]))return true;
                start=i+1;
            }
            if(c is '·' or ',' or ';')start=i+1;
            if(char.IsDigit(c)){if(++run>=9)return true;}
            else if(!(char.IsWhiteSpace(c)||c is '-' or '–' or '‑' or '−' or '(' or ')' or '/' or '_' or '.'))run=0;
        }
        return false;
    }

    internal static string Cell(string text)
    {
        if(text.Length>2048)return "Скрыто";
        var b=new StringBuilder(text.Length);
        foreach(var c in text.EnumerateRunes())
        {
            if(Rune.IsControl(c)||c.Value is '\u2028' or '\u2029'){b.Append(' ');continue;}
            if(Rune.GetUnicodeCategory(c)==UnicodeCategory.Format)continue;
            if(c.IsBmp)b.Append((char)c.Value);
            else b.Append(c.ToString());
        }
        var s=b.ToString().Trim();
        if(PrivateText(s))return "Скрыто";
        if(s.Length>0&&s[0] is '"' or '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠')return "'"+s;
        return s;
    }

    // A reference to the same public address has the same letter within one
    // comparison. Redact even a short intranet name and never share the URL.
    internal static string[] Values(string key,params (GuideFile? File,string Raw)[] fields)
        =>Readings(key,null,fields);

    internal static string[] Readings(string key,Func<string,string>? display,
        params (GuideFile? File,string Raw)[] fields)
    {
        var result=new string[fields.Length];
        Dictionary<string,string>? letters=null;
        for(int i=0;i<fields.Length;i++)
        {
            var (file,raw)=fields[i];
            if(file==null){result[i]=Share(Value(key,raw),display);continue;}
            var cell=FieldReading.For(file,key,raw);
            result[i]=cell.CopyFor(display);
            if(key!="Адрес центра MMS"||!cell.Direct||cell.Secondary==""||
               Handbook.Center(FileTrace.Read(file).Trace) is not {} center||center.Summary!=cell.Secondary)continue;
            letters??=new(StringComparer.Ordinal);
            if(!letters.TryGetValue(center.Address,out var mark))
            {
                if(letters.Count>=3)continue;
                mark="АБВ"[letters.Count].ToString();
                letters[center.Address]=mark;
            }
            string alias=Share("адрес "+mark,display);
            string size=center.Size is >0 and <=16777216?
                " · "+center.Size.ToString("N0",CultureInfo.InvariantCulture).Replace(',','\u202f')+" "+Share("Б",display):"";
            result[i]=Value(key,result[i]+" · "+alias+size);
        }
        return result;
    }

    // Redact the source before giving it to a formatter. Validate its output too:
    // a translated string cannot create another cell, formula or unredacted value.
    internal static string Share(string text,Func<string,string>? display)
    {
        string safe=Cell(text);
        if(display==null)return safe;
        if(safe=="Скрыто"||(!text.Contains('\n')&&!text.Contains('\r')))return Cell(display(safe));
        // A heading and a provenance note are independent phrases. Flatten
        // after localization so a cell stays on one line in either format.
        var lines=text.ReplaceLineEndings("\n").Split('\n',StringSplitOptions.RemoveEmptyEntries);
        return Cell(string.Join(" · ",lines.Select(line=>Cell(display(Cell(line))))));
    }

    internal static string Format(string source,string left,string right,string status,
        string note,ComparisonGroup[] groups,bool table,GuideFile? first=null,GuideFile? second=null,
        Func<string,string>? display=null)
    {
        string Print(string text)=>Share(text,display);
        string[] Pair(ComparedValue field)=>Readings(field.Name,display,(first,field.Left),(second,field.Right));
        string Line(params string[] cells)=>string.Join('\t',cells.Select(Print));
        List<string> lines=[];
        if(table)
        {
            lines.Add(Line("Источник","Раздел","Параметр",left,right));
            foreach(var group in groups)
                foreach(var field in group.Items)
                    lines.Add(Line(source,group.Title,field.Name)+"\t"+string.Join('\t',Pair(field)));
        }
        else
        {
            lines.Add(Print(source));
            lines.Add(Print(left)+" → "+Print(right));
            lines.Add(Print(status));
            foreach(var group in groups)
            {
                lines.Add("");
                lines.Add(Print(group.Title));
                foreach(var field in group.Items)
                {
                    var pair=Pair(field);
                    var a=pair[0];var b=pair[1];
                    var values=field.Changed||pair[0]!=pair[1]?a+" → "+b:
                        field.HasGap||field.Left is Handbook.Absent or "Есть"
                        ?a+" "+Print("(в обоих файлах)"):a+" "+Print("(одинаково)");
                    lines.Add("• "+Print(field.Name)+" — "+values);
                }
            }
            lines.Add("");
            lines.Add(Print(note));
        }
        return string.Join(Environment.NewLine,lines);
    }
}
