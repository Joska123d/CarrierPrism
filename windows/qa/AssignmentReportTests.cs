#if QA
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;
using System.Windows.Controls;
using Event=CarrierSelector.AssignmentHistory.Entry;

namespace CarrierSelector;

internal sealed partial class ShellWindow
{
    void AssignmentReportChecks()
    {
        const string privateText="PRIVATE_123456789012345";
        string before=new('a',64),after=new('b',64);
        byte[] Bytes(object form)=>JsonSerializer.SerializeToUtf8Bytes(form);
        AssignmentHistory.Summary Check(string file,object form,Event state,params string[] packages)
        {
            var info=AssignmentHistory.Parse(file,form is byte[] data?data:Bytes(form));
            Lab.Require(info.Type==state&&info.Packages.SequenceEqual(packages)&&
                !JsonSerializer.Serialize(info).Contains(privateText),"private single-file history "+state);
            return info;
        }
        var slot=new{slot="kOne",plmn="25020",bundle="Vodafone_hu.bundle"};
        var planFile=new{before,after,slots=new[]{slot,slot with {slot="kTwo",bundle="MobiCom_mn.bundle"}}};
        var remove=new{action="remove-imsi",removed=2,before,after};
        var status=new{ipcc_installation_completed=true,log_error=(string?)null,nr_data_verified=false};
        var row=new{slot="kTwo",plmn="25002",expected=(string?)"MTN_cy.bundle",selected=(string?)"MTN_cy.bundle",verified=true};
        var result=new{catalog_verified=true,installation=status,slots=new[]{row}};
        var log=new{schema=1,udid_hash=before,target="/var/mobile/Library/Carrier Bundles/iPhone",
            source=privateText,link=privateText,exported=privateText,payload_hash=(string?)null,phase="created",complete=false};
        Check("plan.json",planFile,Event.Plan,"Vodafone_hu","MobiCom_mn");
        Check("plan.json",remove,Event.RemovePlan);
        Check("plan.json",new{action="remove-imsi",removed=0,sims="2",before,after=before},Event.NoRemoval);
        Check("plan.json",new{action="remove-imsi",removed=1,sims="1",before,after},Event.RemovePlan);
        Check("plan.json",new{action="remove-imsi",removed=2,sims="1",before,after},Event.Unsupported);
        Check("plan.json",planFile with {slots=[slot,slot]},Event.Unsupported);
        Check("plan.json",planFile with {slots=[]},Event.Unsupported);
        Check("plan.json",planFile with {before="short"},Event.Unsupported);
        Check("plan.json",planFile with {slots=[slot with {plmn="2500x"}]},Event.Unsupported);
        Check("plan.json",planFile with {slots=[slot with {slot="kThree"}]},Event.Unsupported);
        Check("plan.json",planFile with {slots=[slot with {bundle="MTN_cy.bundle.bak"}]},Event.Unsupported);
        var partial=Check("plan.json",planFile with {slots=[slot,slot with {slot="kTwo",bundle=privateText+".bundle"}]},
            Event.Plan,"Vodafone_hu");
        Lab.Require(partial.Skipped,"unknown package is withheld");
        Check("result.json",result,Event.Result,"MTN_cy");
        Check("result.json",result with {slots=[row with {expected=null}]},Event.Result,"MTN_cy");
        Check("result.json",result with {slots=[row with {selected=null,verified=false}]},Event.Unconfirmed,"MTN_cy");
        Check("result.json",result with {installation=status with {log_error=privateText}},Event.Unconfirmed,"MTN_cy");
        Check("result.json",result with {slots=[row with {selected="Vodafone_ro.bundle"}]},Event.Unconfirmed,"MTN_cy","Vodafone_ro");
        Check("result.json",new{result.catalog_verified,result.installation,result.slots,rolled_back=true},Event.Rollback,"MTN_cy");
        Check("result.json",result with {catalog_verified=false},Event.Unsupported);
        Check("result.json",new{result.catalog_verified,result.installation,result.slots,rolled_back="true"},Event.Unsupported);
        foreach(var value in new[]{privateText+".bundle",@"C:\PRIVATE_123456789012345\MTN_cy.bundle",
            "mtn_cy.bundle","MTN_cy\u202e.bundle","MTN_cy\n.bundle","MTN_cy.bundle.bundle"})
        {
            var hidden=Check("result.json",result with {slots=[row with {expected=value,selected=value}]},Event.Result);
            Lab.Require(hidden.Skipped,"no unchecked identifier or path reaches history");
        }
        Check("journal.json",log,Event.Interrupted);
        var journal=log with {phase="placement-observed",complete=true,payload_hash=after,target="/var/mobile/Library/Carrier Bundles/iPad"};
        Check("journal.json",journal,Event.Stage);
        Check("journal.json",log with {schema=2},Event.Unsupported);
        Check("journal.json",log with {phase="unknown"},Event.Unsupported);
        Check("journal.json",log with {target=privateText},Event.Unsupported);
        Check("journal.json",log with {complete=true},Event.Unsupported);
        var broken=new{log.schema,log.udid_hash,log.target,log.source,log.link,log.exported,log.payload_hash,log.phase,
            log.complete,requires_recovery=true,books_restored=false,operation_error=privateText};
        Check("journal.json",broken,Event.RecoveryNeeded);
        Check("journal.json",new{log.schema,log.udid_hash,log.target,log.source,log.link,log.exported,log.payload_hash,
            log.phase,log.complete,requires_recovery=false,books_restored=true,recovered_by=privateText},Event.Recovered);
        Check("plan.json",result,Event.Unsupported);
        Check("result.json",planFile,Event.Unsupported);
        Check("notes.json",planFile,Event.Unsupported);
        Check("plan.json",new byte[AssignmentHistory.Limit+1],Event.TooLarge);
        Check("plan.json","["u8.ToArray(),Event.Unsupported);
        Check("plan.json",Encoding.UTF8.GetBytes(JsonSerializer.Serialize(planFile).Replace("\"slots\":","\"slots\":[],\"slots\":")),Event.Unsupported);
        Check("plan.json",Encoding.UTF8.GetBytes(JsonSerializer.Serialize(planFile).Replace("\"slot\":","\"sl\\u006ft\":\"kTwo\",\"slot\":")),Event.Unsupported);
        Check("plan.json",Encoding.UTF8.GetBytes("\uFEFF"+JsonSerializer.Serialize(planFile)),Event.Plan,"Vodafone_hu","MobiCom_mn");
        Check("plan.json",Encoding.UTF8.GetBytes(new string('[',20)+new string(']',20)),Event.Unsupported);

        // Only a new directory in this QA run. The adjacent record stays locked.
        if(Environment.GetCommandLineArgs() is not [_, "--lab",var folder])throw new InvalidOperationException();
        var home=Path.Combine(folder,"private-history-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        var file=Path.Combine(home,"PLAN.json");
        var data=Bytes(planFile);
        File.WriteAllBytes(file,data);
        using(var neighbor=new FileStream(Path.Combine(home,"result.json"),FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            Lab.Require(AssignmentHistory.Read(file).Type==Event.Plan&&File.ReadAllBytes(file).SequenceEqual(data)&&
                Directory.GetFiles(home).Length==2,"read one local file without writing or relying on siblings");
        }
        Lab.Require(AssignmentHistory.Read(file+":hidden").Type==Event.Unreadable&&
            AssignmentHistory.Read("plan.json").Type==Event.Unreadable&&
            AssignmentHistory.Read(@"\\invalid.example\share\result.json").Type==Event.Unreadable&&
            AssignmentHistory.Read(Path.Combine(home,"private.json")).Type==Event.Unreadable,
            "nonlocal, alternate stream, relative and unrelated files refused");
        using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None))
            Lab.Require(AssignmentHistory.Read(file).Type==Event.Unreadable,"locked history does not expose path");
        File.WriteAllBytes(file,new byte[AssignmentHistory.Limit+1]);
        Lab.Require(AssignmentHistory.Read(file).Type==Event.TooLarge,"oversize file rejected before parsing");

        bool previous=Locale.English;
        try
        {
            foreach(bool en in new[]{false,true})
            {
                Locale.SetLanguage(en?"en":"ru");
                var open=AssignmentReportButton();
                var picker=AssignmentFileDialog();
                Lab.Require(AutomationProperties.GetName(open).Contains(en?"history":"История")&&
                    picker.Title.Contains(en?"history":"истории")&&picker.Filter.EndsWith("|plan.json;result.json;journal.json")&&
                    !picker.Multiselect&&picker.CheckFileExists&&!picker.AddToRecent&&!picker.DereferenceLinks&&picker.RestoreDirectory,
                    "private single-file chooser in both languages");
                Lab.Require(Enum.GetValues<Event>().All(k=>{
                    var s=AssignmentHistory.Description(k);
                    return s.Length>10&&s.Any(c=>c is >= 'А' and <= 'я')!=en;
                }),"all event descriptions localized");
                ShowAssignmentReport(partial);
                sheet.UpdateLayout();
                var text=string.Join(" ",BookVisual<TextBlock>(sheet).Select(x=>x.Text));
                Lab.Require(sheet.Active&&!sheet.Critical&&text.Contains("Vodafone_hu")&&!text.Contains(privateText)&&
                    text.Contains(en?"cannot confirm":"не подтверждает")&&text.Contains(en?"hidden":"скрыты"),
                    "history has explicit limits, conceals unknown names and grants no action");
                sheet.Dismiss();
            }
        }
        finally{Locale.SetLanguage(previous?"en":"ru");}
    }
}
#endif
