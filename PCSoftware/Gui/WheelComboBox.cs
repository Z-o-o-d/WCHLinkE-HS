#nullable enable
namespace LinkEGui;

// Handle wheel input before ComboBox's focus-dependent default behavior.
// Leave an expanded list to WPF so it scrolls and selects normally.
public sealed partial class WheelComboBox : ComboBox
{
    int remainder;
    double lastInput;
    const int DeltaPerNotch=120;

    protected override void OnPreviewMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
    {
        if(IsDropDownOpen){base.OnPreviewMouseWheel(e);return;}
        if(!IsEnabled)return;
        e.Handled=true;
        StepWheel(e.Delta);
    }

    internal void StepWheel(int delta)
    {
        if(!IsEnabled||IsDropDownOpen||SelectedIndex<0||Items.Count<2||delta==0)return;
        var now=System.Diagnostics.Stopwatch.GetTimestamp()*1000.0/System.Diagnostics.Stopwatch.Frequency;
        if(now-lastInput>500 || Math.Sign(delta)!=Math.Sign(remainder))remainder=0;
        lastInput=now;
        remainder+=delta;
        int steps=remainder/DeltaPerNotch;
        remainder%=DeltaPerNotch;
        if(steps==0)return;
        int next=Math.Max(0,Math.Min(SelectedIndex-steps,Items.Count-1));
        if(next!=SelectedIndex)SelectedIndex=next;
    }
}
