using System;

namespace KatanaPowerToggle
{
    public enum AutoAction
    {
        None,
        SwitchToBattery,
        SwitchToAc
    }

    public class AutoSwitchCoordinator
    {
        private bool _enabled;
        private bool _lastKnownOnline;
        private bool? _pendingTarget;

        public AutoSwitchCoordinator(bool initialPowerOnline, bool enabled)
        {
            _lastKnownOnline = initialPowerOnline;
            _enabled = enabled;
            _pendingTarget = null;
        }

        public bool Enabled
        {
            get { return _enabled; }
        }

        public bool LastKnownOnline
        {
            get { return _lastKnownOnline; }
        }

        public bool HasPendingTransition
        {
            get { return _pendingTarget.HasValue; }
        }

        public void SetEnabled(bool enabled, bool currentPowerOnline)
        {
            _enabled = enabled;
            _lastKnownOnline = currentPowerOnline;
            _pendingTarget = null;
        }

        public void OnManualOverride(bool currentPowerOnline)
        {
            _lastKnownOnline = currentPowerOnline;
            _pendingTarget = null;
        }

        public bool OnPowerLineObserved(bool currentPowerOnline, out bool targetOnline)
        {
            targetOnline = currentPowerOnline;
            if (currentPowerOnline == _lastKnownOnline)
            {
                return false;
            }

            _lastKnownOnline = currentPowerOnline;
            if (!_enabled)
            {
                return false;
            }

            _pendingTarget = currentPowerOnline;
            return true;
        }

        public AutoAction ResolveAfterDebounce(bool actualPowerOnline)
        {
            if (!_enabled || !_pendingTarget.HasValue)
            {
                _pendingTarget = null;
                return AutoAction.None;
            }

            bool wanted = _pendingTarget.Value;
            _pendingTarget = null;

            if (actualPowerOnline != wanted)
            {
                _lastKnownOnline = actualPowerOnline;
                return AutoAction.None;
            }

            return wanted ? AutoAction.SwitchToAc : AutoAction.SwitchToBattery;
        }
    }
}
