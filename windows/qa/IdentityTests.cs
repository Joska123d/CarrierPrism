#if QA
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static CarrierSelector.Ui;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task IdentityChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                           Action<string,bool,bool> theme,Action<double,double> resize)
    {
        void CheckRow()
        {
            var buttons=((Panel)quickTheme.Parent).Children.OfType<ActionButton>().ToArray();
            double[] ys=buttons.Select(b=>b.TranslatePoint(new Point(b.ActualWidth/2,b.ActualHeight/2),topbar).Y).ToArray();
            Lab.Require(ys.Length==4 && ys.Max()-ys.Min()<=0.3,"theme and caption buttons aligned in "+WindowState+" · "+string.Join("/",ys));
        }
        theme("light",false,false);
        await wait(120);CheckRow();
        WindowState=WindowState.Maximized;await wait(300);CheckRow();
        await shot("max",1);
        resize(1348,844);await wait(220);CheckRow();
        Lab.Require(operators.Count==13&&operators.Select(x=>x.Id).Distinct().Count()==13&&
            operators.All(x=>OperatorIdentity.Image(x.Id)!=null),"13 operators, 13 individual resources");
        Lab.Require(operators.Count(x=>x.Region=="Беларусь")==3,"3 Belarus cards");
        var marked=profiles.Model.Rows.Where(x=>x.OperatorImage!=null).ToArray();
        Lab.Require(marked.Length==9&&marked.Select(x=>x.OperatorImage).Distinct().Count()==9,"all 9 local profiles on 24B156");
        foreach(var test in new[]{("T2","250","20","t2"),("Yota","250","02","yota"),("СберМобайл","250","20","sber"),
            ("МТС","257","02","mtsby"),("MTS","250","01","mts"),("A1","257","01","a1"),("A1","232","01",""),
            ("МегаФон","250","02","mega"),("life:)","257","04","life"),("Новая сеть","250","02","")})
        {
            var line=new SimLine{Operator=test.Item1,Mcc=test.Item2,Mnc=test.Item3,Profile="MobiCom_mn"};
            Lab.Require(OperatorIdentity.Line(line)==test.Item4,"network "+test.Item1+" "+test.Item2);
        }
        ChooseSim("kOne");Navigate(Section.Guide);await wait(100);
        Lab.Require(guideSelection=="t2","opening on selected T2 line");
        await shot("guide",1);
        theme("dark",false,false);
        OpenOperator("mtsby",true);
        await shot("belarus",1.25);
        searchApn.Text="мтс";await wait(100);
        Lab.Require(operators.Count(x=>x.Button.IsVisible)==2,"both MTS entries found");
        searchApn.Text="йота";await wait(100);
        Lab.Require(guideSelection=="yota"&&operators.Count(x=>x.Button.IsVisible)==1,"cyrillic alias");
        searchApn.Text="Нет такой сети";await wait(100);
        Lab.Require(noApn.IsVisible&&!guideBody.IsVisible,"empty guide");
        searchApn.Text="";
        resize(570,590);await wait(120);CheckRow();await shot("narrow",1.5);
        theme("light",true,true);OpenOperator("life",true);
        await wait(350);await shot("narrow-life",1);
        Navigate(Section.Recovery);await wait(70);
        Lab.Require((recoverIcon.Child as Vector)?.Symbol=="phoneOK","connected heading");
        fake.found=false;await Detect();await wait(125);
        Lab.Require((recoverIcon.Child as Vector)?.Symbol=="phoneCable"&&recoverHeading.Text=="Подключите iPhone или iPad","USB prompt for iPhone or iPad");
        await shot("narrow-restore",1.25);
        resize(1348,844);await wait(210);await shot("connect",1);
    }
}
#endif
