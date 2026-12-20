#if QA
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CarrierSelector;
internal sealed partial class ShellWindow
{
    async Task WelcomeChecks(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
                             Action<string,bool,bool> theme,Action<double,double> resize,Action<ButtonBase> click)
    {
        Navigate(Section.Profiles);fake.locked=true;
        await ReadPhone(true);await wait(180);
        watch.Stop();
        Lab.Require(!Connected&&welcomeChoices.Count==2,"two welcome actions");
        int passes=0;
        foreach(var (w,h) in new[]{(1440,940),(1160,810),(1000,725),(885,690),(860,665),(722,640),(718,620),(595,600),(500,590),(480,550)})
        {
            resize(w,h);theme(w%2==0?"light":"dark",false,false);await wait(200);
            Rect BoxOf(FrameworkElement el)=>new(el.TranslatePoint(new Point(),welcome),el.RenderSize);
            var left=BoxOf(welcomeChoices[0].Go);var right=BoxOf(welcomeChoices[1].Go);
            var retry=BoxOf(welcomeRetry);var area=BoxOf(welcomeData);
            Lab.Log($"welcome at {w}x{h} content={welcome.RenderSize} retry {retry.Bottom} links {left.Bottom}/{right.Bottom}");
            Lab.Require(retry.Bottom<=welcome.RenderSize.Height+1.5&&retry.Left>=0&&retry.Right<=area.Right+1,
                "retry fits text panel "+w);
            Lab.Require(!left.IntersectsWith(right)&&Math.Abs(left.Y-right.Y)<1.5&&
                left.Left>=0&&right.Right<welcome.RenderSize.Width,"independent actions aligned "+w);
            foreach(var (card,_,_,_,btn) in welcomeChoices)
            {
                var bounds=BoxOf(card);var r=BoxOf(btn);
                Lab.Require(r.Left>=bounds.Left&&r.Right<=bounds.Right-1&&r.Bottom<=bounds.Bottom,
                    "no card overflow "+w);
            }
            Lab.Require(Math.Abs(BoxOf(welcomeChoices[0].Hint).Top-BoxOf(welcomeChoices[1].Hint).Top)<2,
                "card descriptions aligned "+w);
            if(left.Bottom<=welcome.RenderSize.Height+1.5&&BoxOf(welcomeChoices[1].Card).Bottom<=welcome.RenderSize.Height+1.5)passes++;
            if(w is 1440 or 860 or 595 or 480)await shot("welcome-"+w,1);
        }
        Lab.Require(passes==10,"actions reachable without scrolling on all ten sizes, found "+passes);
        fake.locked=false;await RefreshExplicit();await wait(120);
        Lab.Require(Connected&&!welcome.IsVisible&&profileBody.IsVisible,"returns to SIM after unlock");
    }
}
#endif
