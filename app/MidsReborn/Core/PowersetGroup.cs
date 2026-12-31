using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Mids_Reborn.Core
{
    public class PowersetGroup : IComparable
    {
        public PowersetGroup(string name)
        {
            Name = name;
            Powersets = new Dictionary<string, IPowerset?>(StringComparer.OrdinalIgnoreCase);
        }

        public string Name { get; }

        public IDictionary<string, IPowerset?> Powersets { get; private set; }

        internal void PublishAsRuntimeDefinition()
        {
            if (Powersets is ReadOnlyDictionary<string, IPowerset?>) return;
            Powersets = new ReadOnlyDictionary<string, IPowerset?>(
                new Dictionary<string, IPowerset?>(Powersets, StringComparer.OrdinalIgnoreCase));
        }

        public int CompareTo(object? obj)
        {
            if (obj is PowersetGroup powersetGroup)
                return string.Compare(Name, powersetGroup.Name, StringComparison.OrdinalIgnoreCase);
            throw new ArgumentException("Comparison failed - Passed object was not an Archetype Class!");
        }
    }
}
