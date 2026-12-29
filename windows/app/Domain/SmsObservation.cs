namespace CarrierSelector;

// Observations entered by a person. There is no modem capture, message
// inspection or assumption about a delivery path based on a carrier file.
internal enum SmsKind { Unknown, Personal, Green, Internet, Service, Activation }
internal enum SmsSignal { Unknown, MarkOnly, Both, Missing, OtherLine }
internal enum SmsOutcome { Unknown, Delivered, Failed, Deferred }
internal enum SmsField { Kind, Signal, CellIn, CellOut, WifiIn, WifiOut }
internal enum SmsFinding { Start, Type, Internet, Service, Activation, Line, Ambiguous, Unmarked,
    CellularProblem, Pending, Deferred, DelayedInMissingOut, DelayedOutMissingIn, BothDelayed,
    Incoming, Outgoing, Neither, Partial, NeedControl, Observed }

internal readonly record struct SmsObservation
{
    internal SmsKind Kind {get;private init;}
    internal SmsSignal Signal {get;private init;}
    internal SmsOutcome CellIn {get;private init;}
    internal SmsOutcome CellOut {get;private init;}
    internal SmsOutcome WifiIn {get;private init;}
    internal SmsOutcome WifiOut {get;private init;}
    internal bool Any=>Kind!=SmsKind.Unknown;
    internal bool Personal=>Kind==SmsKind.Personal;
    internal bool Compared=>Personal&&Signal is SmsSignal.MarkOnly or SmsSignal.Both or SmsSignal.Missing;
    internal bool Enabled(SmsField key)=>key switch
    {
        SmsField.Kind=>true,
        SmsField.Signal or SmsField.CellIn or SmsField.CellOut=>Personal,
        SmsField.WifiIn or SmsField.WifiOut=>Compared,
        _=>false
    };
    internal int Index(SmsField key)=>key switch
    {
        SmsField.Kind=>(int)Kind,SmsField.Signal=>(int)Signal,
        SmsField.CellIn=>(int)CellIn,SmsField.CellOut=>(int)CellOut,
        SmsField.WifiIn=>(int)WifiIn,SmsField.WifiOut=>(int)WifiOut,_=>0
    };
    internal SmsObservation Set(SmsField key,int value)
    {
        if(!Enabled(key)||Index(key)==value)return this;
        return key switch
        {
            SmsField.Kind=>new(){Kind=Enum.IsDefined((SmsKind)value)?(SmsKind)value:default},
            SmsField.Signal=>this with{Signal=Enum.IsDefined((SmsSignal)value)?(SmsSignal)value:default,
                WifiIn=default,WifiOut=default},
            SmsField.CellIn=>this with{CellIn=value is 1 or 2?(SmsOutcome)value:default},
            SmsField.CellOut=>this with{CellOut=value is 1 or 2?(SmsOutcome)value:default},
            SmsField.WifiIn=>this with{WifiIn=Enum.IsDefined((SmsOutcome)value)?(SmsOutcome)value:default},
            SmsField.WifiOut=>this with{WifiOut=Enum.IsDefined((SmsOutcome)value)?(SmsOutcome)value:default},
            _=>this
        };
    }

    internal SmsFinding Evaluate()
    {
        if(!Personal)return Kind switch
        {
            SmsKind.Green=>SmsFinding.Type, SmsKind.Internet=>SmsFinding.Internet,
            SmsKind.Service=>SmsFinding.Service, SmsKind.Activation=>SmsFinding.Activation,_=>SmsFinding.Start
        };
        if(Signal==SmsSignal.OtherLine)return SmsFinding.Line;
        if(CellIn==SmsOutcome.Failed||CellOut==SmsOutcome.Failed)return SmsFinding.CellularProblem;
        if(Signal==SmsSignal.Both)return SmsFinding.Ambiguous;
        if(Signal==SmsSignal.Missing)return SmsFinding.Unmarked;
        if(Signal!=SmsSignal.MarkOnly||WifiIn==0&&WifiOut==0)return SmsFinding.Pending;
        // A message received only after cellular service returned is a delay
        // in one direction, not a reason to ignore the other direction.
        if(WifiIn==SmsOutcome.Deferred&&WifiOut==SmsOutcome.Failed)return SmsFinding.DelayedInMissingOut;
        if(WifiOut==SmsOutcome.Deferred&&WifiIn==SmsOutcome.Failed)return SmsFinding.DelayedOutMissingIn;
        if(WifiIn==SmsOutcome.Deferred&&WifiOut==SmsOutcome.Deferred)return SmsFinding.BothDelayed;
        if(WifiIn==SmsOutcome.Deferred||WifiOut==SmsOutcome.Deferred)return SmsFinding.Deferred;
        if(WifiIn==SmsOutcome.Failed&&WifiOut==SmsOutcome.Failed)return SmsFinding.Neither;
        if(WifiIn==SmsOutcome.Failed)return SmsFinding.Incoming;
        if(WifiOut==SmsOutcome.Failed)return SmsFinding.Outgoing;
        if(WifiIn==0||WifiOut==0)return SmsFinding.Partial;
        return CellIn==SmsOutcome.Delivered&&CellOut==SmsOutcome.Delivered?SmsFinding.Observed:SmsFinding.NeedControl;
    }
}
