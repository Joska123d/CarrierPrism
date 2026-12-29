#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task PrismAppearance(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                               Action<string,bool,bool> theme,Action<double,double> resize)
    {
        SetReleaseOptions(false,false);
        Navigate(Section.Downloads);
        foreach(var style in new[]{"light","dark"})
        {
            theme(style,false,false);
            resize(style=="light"?1120:900,740);
            // Put the real field near the lower edge to exercise Windows'
            // upward placement path rather than just setting the preference.
            if(style=="dark")Top=SystemParameters.WorkArea.Bottom-335;
            await wait(220);
            foreach(var picker in new[]{iphone,ios})
            {
                Lab.Require(picker.IsEnabled&&picker.Items.Count>2,"picker has options");
                var original=picker.SelectedItem;
                picker.Focus();
                var pop=(Popup)picker.Template.FindName("PART_Popup",picker);
                // Even if Windows flips the popup, measure its actual bounds.
                var initial=pop.Placement;
                if(style=="dark")pop.Placement=PlacementMode.Top;
                picker.IsDropDownOpen=true;
                try
                {
                    await wait(250);
                    var box=(Border)picker.Template.FindName("body",picker);
                    var menu=(Border)((Border)pop.Child).Child;
                    double top=box.PointToScreen(new Point()).Y;
                    double bottom=box.PointToScreen(new Point(0,box.ActualHeight)).Y;
                    double start=menu.PointToScreen(new Point()).Y;
                    double end=menu.PointToScreen(new Point(0,menu.ActualHeight)).Y;
                    double gap=Math.Max(start-bottom,top-end)/VisualTreeHelper.GetDpi(box).DpiScaleY;
                    Lab.Log($"Picker {style} {(picker==ios?"OS":"model")} gap {gap:F2} DIP, {top}-{bottom} / {start}-{end}");
                    Lab.Require(pop.IsOpen&&gap>=2.9&&gap<=5.2,"separate field and popup surfaces");
                    Lab.Require(box.BorderThickness==new Thickness(1)&&menu.BorderThickness==new Thickness(1),
                                "full continuous outlines");
                }
                finally{picker.IsDropDownOpen=false;pop.Placement=initial;}
                await wait(90);
                Lab.Require(picker.SelectedItem==original,"closing menu preserves selection");
            }
            var search=Search("Поиск прошивки",out var field,_=>{});
            field.Text="27.4";
            Lab.Require(search.BorderThickness==new Thickness(1)&&search.CornerRadius.TopLeft>=8,"rounded search");
            await shot("Inputs-"+style,1);
        }
        strip.Temporary("Нет устройства");
        Lab.Require(strip.PendingExpiry&&strip.FullMessage=="Нет устройства","short notice armed");
        strip.Idle("Ошибка записи","Danger");
        strip.ExpireForTest();
        Lab.Require(!strip.PendingExpiry&&strip.FullMessage=="Ошибка записи","late expiry cannot erase new error");
        strip.Temporary("Нет устройства");
        strip.Begin("Проверка",false);
        strip.ExpireForTest();
        Lab.Require(!strip.PendingExpiry&&strip.FullMessage=="Проверка","late expiry cannot erase progress");
        strip.Idle("");
        var originalFault=fake.pairingFault;
        try
        {
            foreach(var code in new[]{"absent","disconnected","empty"})
            {
                fake.pairingFault=new AdapterException(code,"Устройство не найдено. Подключите iPhone или iPad по USB.");
                await ReadPhone(true);
                Lab.Require(strip.PendingExpiry&&strip.FullMessage.Contains("Устройство не найдено")&&
                            !strip.VisualTimer&&!strip.Sweeping&&!busy,"read -> timed notice "+code);
            }
        }
        finally{fake.pairingFault=originalFault;}
        await wait(6550);
        Lab.Require(strip.FullMessage.Length==0&&!strip.PendingExpiry,"short notice goes away by itself");
    }
}
#endif
