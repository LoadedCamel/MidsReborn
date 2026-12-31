using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mids_Reborn.Core
{
    public class Powerset : IPowerset, IComparable
    {
        private bool _publishedRuntimeDefinition;
        private string _fullName;

        private string? _groupName;
        private PowersetGroup _powersetGroup;

        public Powerset()
        {
            nID = -1;
            nArchetype = -1;
            DisplayName = "New Powerset";
            SetType = Enums.ePowerSetType.None;
            ImageName = string.Empty;
            FullName = string.Empty;
            SetName = string.Empty;
            Description = string.Empty;
            SubName = string.Empty;
            ATClass = string.Empty;
            UIDTrunkSet = string.Empty;
            nIDTrunkSet = -1;
            nIDLinkSecondary = -1;
            UIDLinkSecondary = string.Empty;
            Powers = new IPower[0];
            Power = new int[0];
            nIDMutexSets = new int[0];
            UIDMutexSets = new string[0];
        }

        public Powerset(IPowerset? template)
        {
            nID = template.nID;
            nArchetype = template.nArchetype;
            DisplayName = template.DisplayName;
            SetType = template.SetType;
            ImageName = template.ImageName;
            FullName = template.FullName;
            SetName = template.SetName;
            Description = template.Description;
            SubName = template.SubName;
            ATClass = template.ATClass;
            _powersetGroup = template.GetGroup();
            GroupName = template.GroupName;
            UIDTrunkSet = template.UIDTrunkSet;
            nIDTrunkSet = template.nIDTrunkSet;
            nIDLinkSecondary = template.nIDLinkSecondary;
            UIDLinkSecondary = template.UIDLinkSecondary;
            Powers = new IPower[template.Powers.Length];
            Power = new int[template.Power.Length];
            Array.Copy(template.Power, Power, Power.Length);
            for (var index = 0; index < Powers.Length; ++index)
                Powers[index] = template.Powers[index];
            nIDMutexSets = new int[template.nIDMutexSets.Length];
            UIDMutexSets = new string[template.UIDMutexSets.Length];
            Array.Copy(template.nIDMutexSets, nIDMutexSets, nIDMutexSets.Length);
            Array.Copy(template.UIDMutexSets, UIDMutexSets, UIDMutexSets.Length);
        }

        public Powerset(BinaryReader reader)
        {
            nID = -1;
            Powers = Array.Empty<IPower>();
            DisplayName = reader.ReadString();
            nArchetype = reader.ReadInt32();
            SetType = (Enums.ePowerSetType) reader.ReadInt32();
            ImageName = reader.ReadString();
            FullName = reader.ReadString();
            if (string.IsNullOrEmpty(FullName))
            {
                FullName = "Orphan." + DisplayName.Replace(" ", "_");
            }

            SetName = reader.ReadString();
            Description = reader.ReadString();
            SubName = reader.ReadString();
            ATClass = reader.ReadString();
            UIDTrunkSet = reader.ReadString();
            UIDLinkSecondary = reader.ReadString();
            var num = reader.ReadInt32();
            UIDMutexSets = new string[num + 1];
            nIDMutexSets = new int[num + 1];
            for (var index = 0; index <= num; ++index)
            {
                UIDMutexSets[index] = reader.ReadString();
                nIDMutexSets[index] = reader.ReadInt32();
            }
        }


        private bool _catalogIsModified;
        public bool IsModified
        {
            get => _catalogIsModified;
            set { ThrowIfPublishedDefinition(); _catalogIsModified = value; }
        }

        private bool _catalogIsNew;
        public bool IsNew
        {
            get => _catalogIsNew;
            set { ThrowIfPublishedDefinition(); _catalogIsNew = value; }
        }

        private string _catalogDescription;
        public string Description
        {
            get => _catalogDescription;
            set { ThrowIfPublishedDefinition(); _catalogDescription = value; }
        }

        private string _catalogSetName;
        public string SetName
        {
            get => _catalogSetName;
            set { ThrowIfPublishedDefinition(); _catalogSetName = value; }
        }

        public string FullName
        {
            get => _fullName;
            set
            {
                ThrowIfPublishedDefinition();
                _fullName = value;
                _groupName = null;
            }
        }

        private string _catalogImageName;
        public string ImageName
        {
            get => _catalogImageName;
            set { ThrowIfPublishedDefinition(); _catalogImageName = value; }
        }

        private int[] _catalogPower;
        public int[] Power
        {
            get => _publishedRuntimeDefinition ? (int[])_catalogPower.Clone() : _catalogPower;
            set { ThrowIfPublishedDefinition(); _catalogPower = value; }
        }

        private Enums.ePowerSetType _catalogSetType;
        public Enums.ePowerSetType SetType
        {
            get => _catalogSetType;
            set { ThrowIfPublishedDefinition(); _catalogSetType = value; }
        }

        private string _catalogDisplayName;
        public string DisplayName
        {
            get => _catalogDisplayName;
            set { ThrowIfPublishedDefinition(); _catalogDisplayName = value; }
        }

        private int _catalognArchetype;
        public int nArchetype
        {
            get => _catalognArchetype;
            set { ThrowIfPublishedDefinition(); _catalognArchetype = value; }
        }

        private int _catalognID;
        public int nID
        {
            get => _catalognID;
            set { ThrowIfPublishedDefinition(); _catalognID = value; }
        }

        private string _catalogSubName;
        public string SubName
        {
            get => _catalogSubName;
            set { ThrowIfPublishedDefinition(); _catalogSubName = value; }
        }

        private string _catalogATClass;
        public string ATClass
        {
            get => _catalogATClass;
            set { ThrowIfPublishedDefinition(); _catalogATClass = value; }
        }

        private string _catalogUIDTrunkSet;
        public string UIDTrunkSet
        {
            get => _catalogUIDTrunkSet;
            set { ThrowIfPublishedDefinition(); _catalogUIDTrunkSet = value; }
        }

        private int _catalognIDTrunkSet;
        public int nIDTrunkSet
        {
            get => _catalognIDTrunkSet;
            set { ThrowIfPublishedDefinition(); _catalognIDTrunkSet = value; }
        }

        private string _catalogUIDLinkSecondary;
        public string UIDLinkSecondary
        {
            get => _catalogUIDLinkSecondary;
            set { ThrowIfPublishedDefinition(); _catalogUIDLinkSecondary = value; }
        }

        private int _catalognIDLinkSecondary;
        public int nIDLinkSecondary
        {
            get => _catalognIDLinkSecondary;
            set { ThrowIfPublishedDefinition(); _catalognIDLinkSecondary = value; }
        }

        private string[] _catalogUIDMutexSets;
        public string[] UIDMutexSets
        {
            get => _publishedRuntimeDefinition ? (string[])_catalogUIDMutexSets.Clone() : _catalogUIDMutexSets;
            set { ThrowIfPublishedDefinition(); _catalogUIDMutexSets = value; }
        }

        private int[] _catalognIDMutexSets;
        public int[] nIDMutexSets
        {
            get => _publishedRuntimeDefinition ? (int[])_catalognIDMutexSets.Clone() : _catalognIDMutexSets;
            set { ThrowIfPublishedDefinition(); _catalognIDMutexSets = value; }
        }

        public PowersetGroup GetGroup()
        {
            return _powersetGroup;
        }

        public void SetGroup(PowersetGroup pg)
        {
            ThrowIfPublishedDefinition();
            _powersetGroup = pg;
        }

        internal void PublishAsRuntimeDefinition() => _publishedRuntimeDefinition = true;

        private void ThrowIfPublishedDefinition()
        {
            if (_publishedRuntimeDefinition)
                throw new InvalidOperationException($"Cannot edit published powerset '{FullName}'. Use an editor draft.");
        }

        public string GroupName
        {
            get
            {
                string str;
                if ((str = _groupName) == null)
                {
                    str = _groupName = FullName.Contains(".")
                        ? FullName.Substring(0, FullName.IndexOf(".", StringComparison.Ordinal))
                        : string.Empty;
                }

                return str;
            }
            set { ThrowIfPublishedDefinition(); _groupName = value; }
        }

        private IPower?[] _catalogPowers;
        public IPower?[] Powers
        {
            get => _publishedRuntimeDefinition ? (IPower?[])_catalogPowers.Clone() : _catalogPowers;
            set { ThrowIfPublishedDefinition(); _catalogPowers = value; }
        }

        public bool ClassOk(int nIDClass)
        {
            return Powers.Length == 0 || Powers[0].AllowedForClass(nIDClass);
        }

        public List<string> GetArchetypes()
        {
            if (!string.IsNullOrEmpty(ATClass)) return new List<string> { ATClass };
            if (Powers.Length <= 0) return new List<string>();

            return Powers[0].AdvancedRequirements.GetIncludedClassNames().ToList();
        }

        public void StoreTo(ref BinaryWriter writer)
        {
            writer.Write(DisplayName);
            writer.Write(nArchetype);
            writer.Write((int) SetType);
            writer.Write(ImageName);
            writer.Write(FullName);
            writer.Write(SetName);
            writer.Write(Description);
            writer.Write(SubName);
            writer.Write(ATClass);
            writer.Write(UIDTrunkSet);
            writer.Write(UIDLinkSecondary);
            writer.Write(UIDMutexSets.Length - 1);
            for (var index = 0; index < UIDMutexSets.Length; ++index)
            {
                writer.Write(UIDMutexSets[index]);
                writer.Write(nIDMutexSets[index]);
            }
        }

        public int CompareTo(object? obj)
        {
            if (!(obj is IPowerset powerset))
                throw new ArgumentException("Comparison failed - Passed object was not a Powerset Class!");
            var num = string.Compare(GroupName, powerset.GroupName, StringComparison.OrdinalIgnoreCase);
            if (num == 0)
                num = string.Compare(DisplayName, powerset.DisplayName, StringComparison.OrdinalIgnoreCase);
            return num;
        }

    }
}
