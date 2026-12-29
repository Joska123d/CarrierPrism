#if QA
namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    async Task SettingsExternal(Demo fake,Func<int,Task> wait,Func<string,double,Task> shot,
        Action<double,double> resize,Action<System.Windows.Controls.Primitives.ButtonBase> click)
    {
        Navigate(Section.Settings);resize(680,655);await wait(140);
        await FlushSettings();
        int before=fake.saveSettingsAttempts;
        string previous=savedPreferences.Theme;
        fake.settingsProblem=new AdapterException("SettingsConflict","Файл настроек изменился во время сохранения.");
        QuickTheme();await FlushSettings();await wait(90);
        Lab.Require(fake.saveSettingsAttempts==before+1&&lastSettingsError.Length>0&&previous==savedPreferences.Theme,
            "conflict does not acknowledge the save");
        fake.settingsProblem=null;
        preferences.Compact=!preferences.Compact;
        QueueSettings();await FlushSettings();await wait(260);
        closing=true;
        try {await FlushSettings();}finally{closing=false;}
        Lab.Require(fake.saveSettingsAttempts==before+1&&saveAgain?.IsVisible==true&&
            settingsExplanation?.Text.Contains("Сохранить снова")==true&&savedPreferences.Theme==previous,
            "neither close nor another edit silently resolves an external revision");
        await shot("changed-during-save",1);
        click(saveAgain!);await FlushSettings();await wait(70);
        Lab.Require(fake.saveSettingsAttempts==before+2&&lastSettingsError==""&&
            savedPreferences.Compact==preferences.Compact&&savedPreferences.Theme==preferences.Theme&&
            saveAgain?.IsVisible==false,"explicit retry accepts current changes");
        QueueSettings();await FlushSettings();
        Lab.Require(fake.saveSettingsAttempts==before+3,"normal autosave restored");
    }

    async Task TestLoadProblem(string mode,Func<int,Task> wait,Func<string,double,Task> shot,
                               Action<string,bool,bool> theme,Action<double,double> resize)
    {
        Lab.Require(ready&&filesOnly&&init is {Warning.Length:>0},"warning on start");
        var file=System.IO.Path.Combine(AdapterFiles.LocalRoot,"gui-settings.json");
        var before=System.IO.File.ReadAllBytes(file);
        Lab.Require(!preferences.AutoPackages&&!preferences.AutoCheck&&!pendingSettings,"no automatic work or pending save");
        Navigate(Section.Releases);await wait(180);
        Navigate(Section.Downloads);await wait(160);
        Say("Готово");
        Navigate(Section.Settings);resize(510,640);
        if(mode=="actualprefbad")theme("light",false,false);
        await wait(190);
        string meaning=mode=="actualprefbad"?"README.txt":"более новой";
        Lab.Require(settingsNotice?.IsVisible==true&&settingsExplanation?.Text.Contains(meaning)==true&&
                    saveAgain?.IsVisible==false,"persistent read warning without blind write");
        Lab.Require(!pendingSettings&&!releaseClock.IsEnabled&&checking==null&&versionRequest==null,"no background work");
        await shot("initial",1);
        preferences.Compact=true;QueueSettings();await FlushSettings();await wait(90);
        Lab.Require(settingsNotice?.IsVisible==true&&saveAgain?.IsVisible==true&&lastSettingsError.Length!=0,
                    "retry only for pending changes");
        Lab.Require(before.SequenceEqual(System.IO.File.ReadAllBytes(file)),"unsupported data remains intact");
        System.IO.File.WriteAllText(file,"{\"theme\":\"dark\",\"starred_profiles\":[\"MobiCom_mn\"],\"ios_auto\":false}");
        RetryPreferences();
        for(int i=0;i<80&&(pendingSettings||saving);i++)await wait(35);
        await wait(100);
        Lab.Require(lastSettingsError.Length==0&&settingsNotice?.IsVisible==true&&
                    saveAgain?.IsVisible==false,"save works, restart still needed to read restored choices");
        await using var verify=new AdapterClient(true);
        var actual=await verify.Call<Initialization>("hello");
        Lab.Require(actual.Warning.Length==0&&actual.Settings.Compact&&!actual.Settings.AutoCheck&&
                    actual.Settings.Favorites.Contains("MobiCom_mn")&&
                    actual.Settings.Theme==(mode=="actualprefbad"?"light":"dark")&&actual.Settings.Animations==(mode!="actualprefbad"),
                    "new process loads existing favorites with only intended changes");
        resize(950,720);theme("dark",false,true);await wait(120);
        await shot("recovered",1);
    }

    async Task TestPreferenceRetry(Func<int,Task> wait,Func<string,double,Task> shot,
                                   Action<string,bool,bool> theme,Action<double,double> resize,
                                   Action<System.Windows.Controls.Primitives.ButtonBase> click)
    {
        Lab.Require(ready&&filesOnly,"files only");
        var file=System.IO.Path.Combine(AdapterFiles.LocalRoot,"gui-settings.json");
        ActionButton? Retry()=>BookVisual<ActionButton>(stage).FirstOrDefault(b=>b.IsVisible&&
            System.Windows.Automation.AutomationProperties.GetName(b)=="Сохранить снова");
        Navigate(Section.Settings);resize(510,640);theme("light",false,false);
        preferences.AutoCheck=false;QueueSettings();await FlushSettings();await wait(180);
        Lab.Require(System.IO.File.Exists(file)&&Retry()==null,"preferences saved initially");
        async Task Locked(string name)
        {
            var bytes=System.IO.File.ReadAllBytes(file);
            using(var locked=new System.IO.FileStream(file,System.IO.FileMode.Open,System.IO.FileAccess.Read,System.IO.FileShare.None))
            {
                preferences.Compact=!preferences.Compact;
                QueueSettings();await FlushSettings();await wait(720);
                Lab.Require(!pendingSettings&&!settingsSave.IsEnabled&&savedPreferences.Compact!=preferences.Compact,
                           "failed save does not spin or replace baseline");
                await shot(name,1);
            }
            Lab.Require(System.IO.File.ReadAllBytes(file).SequenceEqual(bytes),"previous settings file unchanged");
        }
        await Locked("locked");
        Navigate(Section.Journal);await wait(60);Navigate(Section.Settings);await wait(155);
        Lab.Require(Retry() is {IsEnabled:true},"retry survives navigation");
        busy=true;UpdateSettingsView();
        Lab.Require(Retry() is {IsEnabled:false},"retry disabled during foreground operation");
        busy=false;UpdateSettingsView();
        click(Retry()!);
        for(int i=0;i<80&&(pendingSettings||saving);i++)await wait(35);
        await wait(60);
        Lab.Require(Retry()==null&&!pendingSettings&&!saving&&savedPreferences.Compact==preferences.Compact,
                    "retry accepts the shown preference");
        await using var verify=new AdapterClient(true);
        var actual=(await verify.Call<Initialization>("hello")).Settings;
        Lab.Require(actual.Compact==preferences.Compact&&actual.AutoCheck==false,"separate worker sees recovered setting");
        theme("dark",false,preferences.Compact);resize(970,740);await wait(120);
        await Locked("locked-dark");
        Lab.Require(Retry()!=null,"second failure visible");
        closing=true;
        try{await FlushSettings();}
        finally{closing=false;}
        actual=(await verify.Call<Initialization>("hello")).Settings;
        Lab.Require(actual.Compact==preferences.Compact&&actual.Theme=="dark","close recovers a transient file lock");
        await shot("saved",1);
    }

    async Task FavoriteCapacity(Func<int,Task> wait,Func<string,double,Task> shot)
    {
        Navigate(Section.Downloads);
        var row=downloads.Model.Rows.First(x=>x.Name=="MobiCom_mn");
        favorites.Clear();
        for(int i=1;i<=2000;i++)favorites.Add("Carrier"+i);
        var had=pendingSettings;
        ToggleFavorite(row);await wait(42);
        Lab.Require(favorites.Count==2000&&!favorites.Contains(row.FavoriteKey)&&pendingSettings==had&&
                    strip.Message.Contains("избранн",StringComparison.OrdinalIgnoreCase),
                    "capacity blocks excessive favorite before queuing any settings");
        await shot("full",1);
        favorites.Remove("Carrier12");
        ToggleFavorite(row);
        Lab.Require(favorites.Count==2000&&row.Favorite&&pendingSettings,"capacity becomes available after removal");
        ToggleFavorite(row);
        Lab.Require(!row.Favorite&&favorites.Count==1999,"remove at capacity");
        strip.Begin("Идёт проверка",true);busy=true;
        try
        {
            favorites.Add("Carrier12");ToggleFavorite(row);
            Lab.Require(strip.Message=="Идёт проверка"&&favorites.Count==2000,"busy progress retained");
        }
        finally{busy=false;strip.Idle("Готово");}
        await FlushSettings();
    }

    async Task TestPreferenceExchange()
    {
        Lab.Require(filesOnly&&ready,"no USB");
        await FlushSettings();
        await using(var other = new AdapterClient(true))
        {
            var chosen=(await other.Call<Initialization>("hello")).Settings;
            chosen.AutoCheck=false;
            chosen.AutoPackages=false;
            chosen.Conserve=true;
            chosen.Favorites=["MTN_cy"];
            await other.Call<Preferences>("settings",chosen);
        }
        preferences.Theme="dark";
        favorites.Add("MobiCom_mn");
        QueueSettings();
        var savingOne=FlushSettings();
        preferences.Compact=true;
        favorites.Add("Tele2_ru");
        QueueSettings();
        await Task.WhenAll(savingOne, FlushSettings());
        await using var verify=new AdapterClient(true);
        var current=(await verify.Call<Initialization>("hello")).Settings;
        Lab.Require(current.Compact&&current.Theme=="dark","latest local values");
        Lab.Require(current.Conserve&&!current.AutoCheck&&!current.AutoPackages,"external choices retained");
        Lab.Require(current.Favorites.Order().SequenceEqual(new[]{"MTN_cy","MobiCom_mn","Tele2_ru"}.Order()),"combined independent stars");
        favorites.Remove("MobiCom_mn");
        QueueSettings();
        await FlushSettings();
        current=(await verify.Call<Initialization>("hello")).Settings;
        Lab.Require(!current.Favorites.Contains("MobiCom_mn")&&current.Favorites.Contains("MTN_cy"),"only one removal");
        foreach(bool value in new[]{true,false})
        {
            Lab.Require(forceOffline.IsEnabled,"offline setting available during idle session");
            forceOffline.IsChecked=value;
            await FlushSettings();
            await using var reloaded = new AdapterClient(true);
            var prefs=(await reloaded.Call<Initialization>("hello")).Settings;
            Lab.Require(prefs.ForceOffline==value&&prefs.Favorites.Contains("MTN_cy"),
                "manual network choice persists with unrelated settings intact");
        }
        busy=true;
        try
        {
            QueueSettings();
            preferences.Theme="light";
            await FlushSettings();
            Lab.Require(pendingSettings,"debounce suspended during busy operation");
            closing=true;
            await FlushSettings();
            current=(await verify.Call<Initialization>("hello")).Settings;
            Lab.Require(!pendingSettings&&current.Theme=="light"&&current.Conserve,
                        "pending preferences survive close while reader is busy");
        }
        finally{busy=closing=false;}
        var large=current.Snapshot();
        large.Favorites=Enumerable.Range(0,2000).Select(i=>new string('Ё',156)+i.ToString("D4")).ToList();
        Preferences stored;
        try{stored=await verify.Call<Preferences>("settings",large);}
        catch(Exception ex){throw new Exception("large Unicode favorites disconnected",ex);}
        Lab.Require(stored.Favorites.SequenceEqual(large.Favorites),"2000 Unicode favorites received intact");
        var tooLarge=large.Snapshot();
        tooLarge.Favorites=Enumerable.Range(0,2000).Select(i=>new string('界',156)+i.ToString("D4")).ToList();
        try
        {
            await verify.Call<Preferences>("settings",tooLarge.ChangesFrom(large));
            throw new Exception("oversize command accepted");
        }
        catch(AdapterException ex)when(ex.Code=="size"){}
        Lab.Require((await verify.Call<Initialization>("hello")).Settings.Favorites.SequenceEqual(large.Favorites),
            "oversize refused before changing saved settings");
        await verify.Call<Preferences>("settings",current);
        Lab.Require((await verify.Call<Initialization>("hello")).Settings.Favorites.SequenceEqual(current.Favorites),
            "following smaller command accepted");
        var intervening=current.Snapshot();
        intervening.Theme="system";
        intervening.Favorites.Add("New_external");
        await verify.Call<Preferences>("settings",intervening);
        preferences.Theme="dark";QueueSettings();await FlushSettings();
        current=(await verify.Call<Initialization>("hello")).Settings;
        Lab.Require(settingsConflict&&current.Theme=="system"&&savedPreferences.Theme=="light",
            "conflicting second window must not overwrite an intervening theme");
        closing=true;
        try{await FlushSettings();}
        finally{closing=false;}
        Lab.Require((await verify.Call<Initialization>("hello")).Settings.Theme=="system",
            "closing keeps the other preference");
        RetryPreferences();
        await FlushSettings();
        current=(await verify.Call<Initialization>("hello")).Settings;
        Lab.Require(!settingsConflict&&current.Theme=="dark"&&current.Favorites.Contains("New_external")&&
            current.Conserve&&!current.AutoCheck,"retry merges the selected preference and preserves external stars");
    }
}
#endif
