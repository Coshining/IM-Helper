#if IMHELPER_APP
using System;
using System.Threading;
using IMHelper.App;

namespace IMHelper.Moments
{
    internal sealed partial class MomentsPanel
    {
        PrivateSuggestion suggestion;
        CancellationTokenRegistration revoked;

        internal void Attach(DesktopScope scope, WeakReference<DesktopTurn> observed)
        {
            verified.Enabled = !group && !synthetic;
            verified.CheckedChanged += delegate {
                if (!verified.Checked) { if (suggestion != null) ClearDraft(); return; }
                if (!Active) return;
                try { suggestion = PrivateSuggestion.Confirm(scope, observed, book, current, true); }
                catch (Exception) { suggestion = null; }
                if (suggestion == null)
                {
                    verified.Checked = false;
                    state.Text = "需要同账号已核验的微信私聊，以及已完整检查的文字动态";
                    return;
                }
                var bound = suggestion;
                revoked = bound.Stop.Register(() => {
                    if (IsDisposed || Disposing) return;
                    Action clear = () => { if (suggestion == bound && !IsDisposed) ClearDraft(); };
                    if (!InvokeRequired) clear();
                    else try { BeginInvoke(clear); } catch (InvalidOperationException) { }
                });
            };
        }

        partial void RevokeSuggestion()
        {
            var old = suggestion;
            if (old == null) return;
            suggestion = null;
            revoked.Dispose();
            old.Dispose();
        }

        partial void ValidateSuggestion()
        {
            try { if (suggestion != null && suggestion.Valid(book, current)) return; }
            catch (Exception) { }
            ClearDraft();
        }

        partial void RequestSuggestion() { GenerateOnce(); }

        async void GenerateOnce()
        {
            ValidateSuggestion();
            var bound = suggestion;
            if (bound == null || !verified.Checked)
            {
                state.Text = "请先核实作者与当前私聊身份";
                return;
            }
            if (bound.Started) { state.Text = "本次授权已使用，重新生成须解除关联后再次核实"; return; }
            try
            {
                var result = await bound.Generate(this, PrivateSuggestion.Replies);
                if (!Active || suggestion != bound) return;
                if (result == null || String.IsNullOrWhiteSpace(result.First) || !bound.Valid(book, current))
                {
                    state.Text = result == null ? "轮次失效，已取消" : result.Risk;
                    ClearDraft(); return;
                }
                draft.Text = result.First; draft.ReadOnly = false;
                state.Text = "仅本次私聊草稿 · 未发送，请核对内容";
            }
            catch (Exception)
            {
                if (Active && suggestion == bound) { ClearDraft(); state.Text = "本次生成失败，已取消关联"; }
            }
        }
    }
}
#endif
