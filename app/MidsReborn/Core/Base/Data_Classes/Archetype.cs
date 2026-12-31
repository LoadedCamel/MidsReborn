using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Display;

namespace Mids_Reborn.Core.Base.Data_Classes
{
    public class Archetype : IComparable
    {
        internal static string NormalizeClassName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            var name = value.Trim();
            return name.StartsWith("class_", StringComparison.OrdinalIgnoreCase)
                ? "Class_" + name["class_".Length..]
                : name;
        }

        // The binary database and legacy editor still expose these level-50 summaries.
        // Published catalogs use AttributeProfile for level- and channel-specific math.
        private LegacyAttributeSummary _legacyAttributes;

        private struct LegacyAttributeSummary
        {
            public int Hitpoints;
            public float HitPointCap;
            public float ResistanceCap;
            public float DamageCap;
            public float RechargeCap;
            public float RegenerationCap;
            public float RecoveryCap;
            public float PerceptionCap;
            public float BaseRecovery;
            public float BaseRegeneration;
            public float BaseThreat;
        }

        private bool _publishedRuntimeDefinition;
        private bool _isModified;
        private bool _isNew;
        public bool IsModified
        {
            get => _isModified;
            set { ThrowIfPublishedDefinition(); _isModified = value; }
        }
        public bool IsNew
        {
            get => _isNew;
            set { ThrowIfPublishedDefinition(); _isNew = value; }
        }

        internal void PublishAsRuntimeDefinition() => _publishedRuntimeDefinition = true;

        private void ThrowIfPublishedDefinition()
        {
            if (_publishedRuntimeDefinition)
                throw new InvalidOperationException($"Cannot edit published archetype '{ClassName}'. Use an editor draft.");
        }

        public Image? Image(List<string> atImages)
        {
            var img = atImages.FirstOrDefault(i => i.Contains(ClassName));
            return System.Drawing.Image.FromFile(img ?? throw new InvalidOperationException());
        }

        public Archetype()
        {
            BaseThreat = 1f;
            BaseRegen = 1f;
            BaseRecovery = 1.67f;
            Playable = true;
            PoolGroup = "POOL";
            EpicGroup = "EPIC";
            SecondaryGroup = string.Empty;
            PrimaryGroup = string.Empty;
            ClassName = string.Empty;
            PerceptionCap = 1153f;
            Ancillary = Array.Empty<int>();
            Secondary = Array.Empty<int>();
            Primary = Array.Empty<int>();
            Origin = Array.Empty<string>();
            RecoveryCap = 5f;
            RegenCap = 20f;
            DamageCap = 4f;
            RechargeCap = 5f;
            ResCap = 0.9f;
            DescShort = string.Empty;
            DescLong = string.Empty;
            HPCap = 5000f;
            Hitpoints = 5000;
            ClassType = Enums.eClassType.None;
            DisplayName = string.Empty;
            Origin = new[]
            {
                "Magic",
                "Mutation",
                "Natural",
                "Science",
                "Technology"
            };
            DisplayName = "New Archetype";
            ClassName = "NewClass";
        }

        public Archetype(Archetype? template) : this()
        {
            ArgumentNullException.ThrowIfNull(template);
            Idx = template.Idx;
            DisplayName = template.DisplayName;
            HPCap = template.HPCap;
            Hitpoints = template.Hitpoints;
            DescLong = template.DescLong;
            DescShort = template.DescShort;
            ResCap = template.ResCap;
            Origin = (string[]) template.Origin.Clone();
            Primary = (int[]) template.Primary.Clone();
            Secondary = (int[]) template.Secondary.Clone();
            Ancillary = (int[]) template.Ancillary.Clone();
            ClassName = template.ClassName;
            ClassType = template.ClassType;
            Column = template.Column;
            PrimaryGroup = template.PrimaryGroup;
            SecondaryGroup = template.SecondaryGroup;
            Playable = template.Playable;
            RechargeCap = template.RechargeCap;
            DamageCap = template.DamageCap;
            RecoveryCap = template.RecoveryCap;
            RegenCap = template.RegenCap;
            BaseRecovery = template.BaseRecovery;
            BaseRegen = template.BaseRegen;
            BaseThreat = template.BaseThreat;
            PerceptionCap = template.PerceptionCap;
        }

        public Archetype(BinaryReader reader) : this()
        {
            DisplayName = reader.ReadString();
            Hitpoints = reader.ReadInt32();
            HPCap = reader.ReadSingle();
            DescLong = reader.ReadString();
            ResCap = reader.ReadSingle();
            var num = reader.ReadInt32();
            Origin = new string[num + 1];
            for (var index = 0; index <= num; ++index)
                Origin[index] = reader.ReadString();
            ClassName = reader.ReadString();
            ClassType = (Enums.eClassType) reader.ReadInt32();
            Column = reader.ReadInt32();
            DescShort = reader.ReadString();
            PrimaryGroup = reader.ReadString();
            SecondaryGroup = reader.ReadString();
            Playable = reader.ReadBoolean();
            RechargeCap = reader.ReadSingle();
            DamageCap = reader.ReadSingle();
            RecoveryCap = reader.ReadSingle();
            RegenCap = reader.ReadSingle();
            BaseRecovery = reader.ReadSingle();
            BaseRegen = reader.ReadSingle();
            BaseThreat = reader.ReadSingle();
            PerceptionCap = reader.ReadSingle();
        }

        private int _catalogIdx;
        public int Idx
        {
            get => _catalogIdx;
            set { ThrowIfPublishedDefinition(); _catalogIdx = value; }
        }

        private string _catalogDisplayName;
        public string DisplayName
        {
            get => _catalogDisplayName;
            set { ThrowIfPublishedDefinition(); _catalogDisplayName = value; }
        }

        private Enums.eClassType _catalogClassType;
        public Enums.eClassType ClassType
        {
            get => _catalogClassType;
            set { ThrowIfPublishedDefinition(); _catalogClassType = value; }
        }

        public int Hitpoints
        {
            get => _legacyAttributes.Hitpoints;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.Hitpoints = value; }
        }

        public float HPCap
        {
            get => _legacyAttributes.HitPointCap;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.HitPointCap = value; }
        }

        private string _catalogDescLong;
        public string DescLong
        {
            get => _catalogDescLong;
            set { ThrowIfPublishedDefinition(); _catalogDescLong = value; }
        }

        private string _catalogDescShort;
        public string DescShort
        {
            get => _catalogDescShort;
            set { ThrowIfPublishedDefinition(); _catalogDescShort = value; }
        }

        public float ResCap
        {
            get => _legacyAttributes.ResistanceCap;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.ResistanceCap = value; }
        }

        public float RechargeCap
        {
            get => _legacyAttributes.RechargeCap;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.RechargeCap = value; }
        }

        public float DamageCap
        {
            get => _legacyAttributes.DamageCap;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.DamageCap = value; }
        }

        public float RegenCap
        {
            get => _legacyAttributes.RegenerationCap;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.RegenerationCap = value; }
        }

        public float RecoveryCap
        {
            get => _legacyAttributes.RecoveryCap;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.RecoveryCap = value; }
        }

        private string[] _catalogOrigin;
        public string[] Origin
        {
            get => _publishedRuntimeDefinition ? (string[])_catalogOrigin.Clone() : _catalogOrigin;
            set { ThrowIfPublishedDefinition(); _catalogOrigin = value; }
        }

        private int[] _catalogPrimary;
        public int[] Primary
        {
            get => _publishedRuntimeDefinition ? (int[])_catalogPrimary.Clone() : _catalogPrimary;
            set { ThrowIfPublishedDefinition(); _catalogPrimary = value; }
        }

        private int[] _catalogSecondary;
        public int[] Secondary
        {
            get => _publishedRuntimeDefinition ? (int[])_catalogSecondary.Clone() : _catalogSecondary;
            set { ThrowIfPublishedDefinition(); _catalogSecondary = value; }
        }

        private int[] _catalogAncillary;
        public int[] Ancillary
        {
            get => _publishedRuntimeDefinition ? (int[])_catalogAncillary.Clone() : _catalogAncillary;
            set { ThrowIfPublishedDefinition(); _catalogAncillary = value; }
        }

        public float PerceptionCap
        {
            get => _legacyAttributes.PerceptionCap;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.PerceptionCap = value; }
        }

        private string _catalogClassName;
        public string ClassName
        {
            get => _catalogClassName;
            set { ThrowIfPublishedDefinition(); _catalogClassName = value; }
        }

        /// <summary>
        /// The named, level-specific class data used by a published runtime catalog.
        /// Import and editor copies leave this unbound until their class records are published.
        /// Legacy scalar cap fields remain for old binary databases and editor compatibility.
        /// </summary>
        public ClassAttributeProfile? AttributeProfile { get; private set; }

        internal void BindAttributeProfile(ClassAttributeProfile? profile)
        {
            ThrowIfPublishedDefinition();
            AttributeProfile = profile;
        }

        private int _catalogColumn;
        public int Column
        {
            get => _catalogColumn;
            set { ThrowIfPublishedDefinition(); _catalogColumn = value; }
        }

        private string _catalogPrimaryGroup;
        public string PrimaryGroup
        {
            get => _catalogPrimaryGroup;
            set { ThrowIfPublishedDefinition(); _catalogPrimaryGroup = value; }
        }

        private string _catalogSecondaryGroup;
        public string SecondaryGroup
        {
            get => _catalogSecondaryGroup;
            set { ThrowIfPublishedDefinition(); _catalogSecondaryGroup = value; }
        }

        public string EpicGroup { get; }

        private string PoolGroup { get; set; }

        private bool _catalogPlayable;
        public bool Playable
        {
            get => _catalogPlayable;
            set { ThrowIfPublishedDefinition(); _catalogPlayable = value; }
        }

        private bool _catalogPet;
        public bool Pet
        {
            get => _catalogPet;
            set { ThrowIfPublishedDefinition(); _catalogPet = value; }
        }

        public float BaseRecovery
        {
            get => _legacyAttributes.BaseRecovery;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.BaseRecovery = value; }
        }

        public float BaseRegen
        {
            get => _legacyAttributes.BaseRegeneration;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.BaseRegeneration = value; }
        }

        public float BaseThreat
        {
            get => _legacyAttributes.BaseThreat;
            set { ThrowIfPublishedDefinition(); _legacyAttributes.BaseThreat = value; }
        }

        public bool Hero => ClassType == Enums.eClassType.Hero || ClassType == Enums.eClassType.HeroEpic;

        public bool Epic => ClassType == Enums.eClassType.HeroEpic || ClassType == Enums.eClassType.VillainEpic;

        public int CompareTo(object? obj)
        {
            if (obj == null)
                throw new ArgumentNullException(nameof(obj));

            if (!(obj is Archetype archetype))
                throw new ArgumentException("Comparison failed - Passed object was not an Archetype Class!");
            if (Playable & !archetype.Playable)
                return -1;
            if (!Playable & archetype.Playable)
                return 1;
            if ((ClassType == Enums.eClassType.None) & (archetype.ClassType != Enums.eClassType.None))
                return 1;
            if ((ClassType != Enums.eClassType.None) & (archetype.ClassType == Enums.eClassType.None))
                return -1;
            if (ClassType > archetype.ClassType)
                return 1;
            if (ClassType < archetype.ClassType)
                return -1;
            var classNameMatch = string.Compare(ClassName, archetype.ClassName, StringComparison.OrdinalIgnoreCase);
            if (classNameMatch != 0) return classNameMatch;
            if (Column > archetype.Column) return 1;
            return Column < archetype.Column ? 1 : 0;
        }

        public void StoreTo(ref BinaryWriter writer)
        {
            writer.Write(DisplayName);
            writer.Write(Hitpoints);
            writer.Write(HPCap);
            writer.Write(DescLong);
            writer.Write(ResCap);
            writer.Write(Origin.Length - 1);
            foreach (var index in Origin)
                writer.Write(index);

            writer.Write(ClassName);
            writer.Write((int) ClassType);
            writer.Write(Column);
            writer.Write(DescShort);
            writer.Write(PrimaryGroup);
            writer.Write(SecondaryGroup);
            writer.Write(Playable);
            writer.Write(RechargeCap);
            writer.Write(DamageCap);
            writer.Write(RecoveryCap);
            writer.Write(RegenCap);
            writer.Write(BaseRecovery);
            writer.Write(BaseRegen);
            writer.Write(BaseThreat);
            writer.Write(PerceptionCap);
        }

        public PopUp.PopupData PopInfo()
        {
            var popupData = new PopUp.PopupData();
            var index1 = popupData.Add();
            popupData.Sections[index1].Add(DisplayName, PopUp.Colors.Title, 1.25f);
            popupData.Sections[index1].Add(DescShort, PopUp.Colors.Effect);
            popupData.Sections[index1].Add(DescLong, PopUp.Colors.Text, 0.9f, FontStyle.Bold, 1);
            var index2 = popupData.Add();
            popupData.Sections[index2]
                .Add(
                    "You can't change archetype once a build has been started.\nIf you want to pick a different archetype, you need to clear the current build and start a new one.",
                    PopUp.Colors.Effect, 0.9f);
            return popupData;
        }

        public static string[] GetNpcClasses()
        {
            return new[]
            {
                "Henchman",
                "Pet",
                "Arch-villain",
                "Elite Boss",
                "Boss",
                "Police",
                "Hamidon",
                "Giant Monster",
                "Rularuu",
                "Boss Signature Pets",
                "Lieutenant",
                "Lt_LongRangeDrone",
                "Minion",
                "Monument",
                "Sniper",
                "OilSlickTarget",
                "PracticeBot",
                "Underling",
                "Swarm",
                "Minion_UnkillableNPC",
                "Reichsman",
                ""
            };
        }
    }
}
