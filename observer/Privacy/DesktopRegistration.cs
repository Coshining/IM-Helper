#if IMHELPER_APP
using System;
using System.Threading;
using IMHelper.Privacy;

namespace IMHelper.App
{
    internal sealed partial class DesktopModules
    {
        private int privacyBound;

        internal void BindPrivacy(PrivacyRegistry registry)
        {
            if (registry == null) throw new ArgumentNullException("registry");
            if (Interlocked.Exchange(ref privacyBound, 1) != 0) throw new InvalidOperationException("禁止重复装配隐私模块");
            BindMemoryPrivacy(registry);
            BindDecisionsPrivacy(registry);
            BindContextPrivacy(registry);
            BindLearningPrivacy(registry);
            BindRepliesPrivacy(registry);
            BindMomentsPrivacy(registry);
            BindPluginsPrivacy(registry);
            BindWeixinPrivacy(registry);
        }

        partial void BindMemoryPrivacy(IPrivacyRegistration registry);
        partial void BindDecisionsPrivacy(IPrivacyRegistration registry);
        partial void BindContextPrivacy(IPrivacyRegistration registry);
        partial void BindLearningPrivacy(IPrivacyRegistration registry);
        partial void BindRepliesPrivacy(IPrivacyRegistration registry);
        partial void BindMomentsPrivacy(IPrivacyRegistration registry);
        partial void BindPluginsPrivacy(IPrivacyRegistration registry);
        partial void BindWeixinPrivacy(IPrivacyRegistration registry);
    }
}
#endif
