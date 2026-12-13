#if IMHELPER_APP
using System;
using System.Collections.Generic;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        private readonly Dictionary<PrivacyModule, Func<PrivacyTarget, bool>> drains =
            new Dictionary<PrivacyModule, Func<PrivacyTarget, bool>>();

        internal void RegisterPrivacyDrain(PrivacyModule module, Func<PrivacyTarget, bool> drain)
        {
            if (!Enum.IsDefined(typeof(PrivacyModule), module) || drain == null || drain.GetInvocationList().Length != 1)
                throw new ArgumentException();
            drains.Add(module, drain);
        }

        internal bool DrainPrivacy(PrivacyTarget target)
        {
            target.Validate();
            bool complete = true;
            foreach (PrivacyModule module in Enum.GetValues(typeof(PrivacyModule)))
            {
                Func<PrivacyTarget, bool> drain;
                try
                {
                    if (!drains.TryGetValue(module, out drain) || !drain(target)) complete = false;
                }
                catch (Exception) { complete = false; }
            }
            return complete;
        }
    }
}
#endif
