using System;
using System.Collections.Generic;
using System.Linq;

namespace IMHelper.Privacy
{
    public sealed class PrivacyRegistry : IPrivacyRegistration
    {
        internal sealed class Pair
        {
            internal readonly IPrivacyCleaner Cleaner;
            internal readonly IPrivacyInventory Inventory;

            internal Pair(IPrivacyCleaner cleaner, IPrivacyInventory inventory)
            { Cleaner = cleaner; Inventory = inventory; }

            internal bool Supports(PrivacyModule module, PrivacyTarget target)
            { return Cleaner.Module == module && Inventory.Module == module && Cleaner.Supports(target); }
        }

        private readonly Dictionary<PrivacyModule, Pair> pairs = new Dictionary<PrivacyModule, Pair>();

        internal Pair Find(PrivacyModule module)
        {
            Pair pair;
            lock (pairs) return pairs.TryGetValue(module, out pair) ? pair : null;
        }

        public void Register(IPrivacyCleaner cleaner, IPrivacyInventory inventory)
        {
            if (cleaner == null || inventory == null || ReferenceEquals(cleaner, inventory))
                throw new ArgumentException("需要独立清理器和盘点器");
            var module = cleaner.Module;
            if (!Enum.IsDefined(typeof(PrivacyModule), module) || inventory.Module != module)
                throw new ArgumentException("模块不匹配");
            lock (pairs)
            {
                if (pairs.ContainsKey(module) || pairs.Values.Any(pair => ReferenceEquals(pair.Cleaner, cleaner) ||
                    ReferenceEquals(pair.Inventory, inventory) || ReferenceEquals(pair.Cleaner, inventory) ||
                    ReferenceEquals(pair.Inventory, cleaner))) throw new InvalidOperationException("禁止重复注册");
                pairs.Add(module, new Pair(cleaner, inventory));
            }
        }
    }
}
