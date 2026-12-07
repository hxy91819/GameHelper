using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace GameHelper.Desktop;

/// <summary>Exposes actual speed to range clients while the WPF track uses non-linear positions.</summary>
public sealed class GameSpeedSlider : Slider
{
    protected override AutomationPeer OnCreateAutomationPeer() => new SpeedPeer(this);

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        if (UIElementAutomationPeer.FromElement(this) is SpeedPeer peer)
            peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty,
                GameSpeedScale.RoundToTick(GameSpeedScale.ToSpeed(oldValue)),
                GameSpeedScale.RoundToTick(GameSpeedScale.ToSpeed(newValue)));
    }

    private sealed class SpeedPeer(GameSpeedSlider slider) : FrameworkElementAutomationPeer(slider), IRangeValueProvider
    {
        protected override string GetClassNameCore() => nameof(Slider);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);
        public bool IsReadOnly => !IsEnabled();
        public double Minimum => LibraryGameItem.MinSpeedValue;
        public double Maximum => LibraryGameItem.MaxSpeedValue;
        public double Value => GameSpeedScale.RoundToTick(GameSpeedScale.ToSpeed(slider.Value));
        public double SmallChange => 0.1;
        public double LargeChange => double.NaN; // The same page movement covers different speeds along the track.

        public void SetValue(double value)
        {
            if (IsReadOnly) throw new ElementNotEnabledException();
            if (!double.IsFinite(value) || value < Minimum || value > Maximum)
                throw new ArgumentOutOfRangeException(nameof(value));
            slider.SetCurrentValue(ValueProperty, GameSpeedScale.ToPosition(GameSpeedScale.RoundToTick(value)));
        }
    }
}
