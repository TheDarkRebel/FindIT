using System.Windows;
using System.Windows.Media.Animation;

namespace FileOrder;

internal sealed class SidebarWidthAnimation : AnimationTimeline {
    public double From { get; init; }
    public double To { get; init; }
    public override Type TargetPropertyType => typeof(GridLength);

    protected override Freezable CreateInstanceCore() => new SidebarWidthAnimation { From = From, To = To };

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock clock) {
        var progress = clock.CurrentProgress.GetValueOrDefault();
        var eased = progress * progress * (3 - 2 * progress);
        return new GridLength(From + (To - From) * eased);
    }
}
