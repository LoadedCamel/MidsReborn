using System;
using System.IO;
using System.Linq;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core
{
    public class Enhancement : IEnhancement
    {
        private IPower? _power;
        private bool _publishedRuntimeDefinition;

        public Enhancement()
        {
            UID = string.Empty;
            Name = "New Enhancement";
            ShortName = "NewEnh";
            Desc = string.Empty;
            TypeID = Enums.eType.Normal;
            //SubTypeID = Enums.eSubtype.None;
            SubTypeID = 0;
            Image = string.Empty;
            nIDSet = -1;
            EffectChance = 1f;
            LevelMax = 52;
            UIDSet = string.Empty;
            _power = new Power
            {
                PowerType = Enums.ePowerType.Boost,
                DisplayName = Name,
                FullName = UID
            };
            BuffMode = Enums.eBuffDebuff.Any;
            ClassID = Array.Empty<int>();
            Effect = Array.Empty<Enums.sEffect>();
            RecipeName = string.Empty;
            RecipeIDX = -1;
            UID = string.Empty;
            IsProc = false;
            IsScalable = false;
        }

        public Enhancement(IEnhancement iEnh)
        {
            StaticIndex = iEnh.StaticIndex;
            Name = iEnh.Name;
            ShortName = iEnh.ShortName;
            Desc = iEnh.Desc;
            TypeID = iEnh.TypeID;
            SubTypeID = iEnh.SubTypeID;
            Image = iEnh.Image;
            ImageIdx = iEnh.ImageIdx;
            nIDSet = iEnh.nIDSet;
            UIDSet = iEnh.UIDSet;
            EffectChance = iEnh.EffectChance;
            LevelMin = iEnh.LevelMin;
            LevelMax = iEnh.LevelMax;
            Unique = iEnh.Unique;
            MutExID = iEnh.MutExID;
            BuffMode = iEnh.BuffMode;
            _power = new Power(iEnh.GetPower());
            ClassID = new int[iEnh.ClassID.Length];
            for (var index = 0; index <= ClassID.Length - 1; ++index)
                ClassID[index] = iEnh.ClassID[index];
            Effect = new Enums.sEffect[iEnh.Effect.Length];
            for (var index = 0; index <= Effect.Length - 1; ++index)
            {
                Effect[index].Mode = iEnh.Effect[index].Mode;
                Effect[index].BuffMode = iEnh.Effect[index].BuffMode;
                Effect[index].Enhance.ID = iEnh.Effect[index].Enhance.ID;
                Effect[index].Enhance.SubID = iEnh.Effect[index].Enhance.SubID;
                Effect[index].Schedule = iEnh.Effect[index].Schedule;
                Effect[index].Multiplier = iEnh.Effect[index].Multiplier;
                if (iEnh.Effect[index].FX != null)
                    Effect[index].FX = iEnh.Effect[index].FX.Clone() as IEffect;
            }

            UID = iEnh.UID;
            IsProc = iEnh.IsProc;
            IsScalable = iEnh.IsScalable;
            RecipeName = iEnh.RecipeName;
            RecipeIDX = iEnh.RecipeIDX;
            Superior = iEnh.Superior;
        }

        public Enhancement(BinaryReader reader)
        {
            RecipeIDX = -1;
            IsModified = false;
            IsNew = false;
            StaticIndex = reader.ReadInt32();
            Name = reader.ReadString();
            ShortName = reader.ReadString();
            Desc = reader.ReadString();
            TypeID = (Enums.eType)reader.ReadInt32();
            //SubTypeID = (Enums.eSubtype)reader.ReadInt32();
            SubTypeID = reader.ReadInt32();
            ClassID = new int[reader.ReadInt32() + 1];
            for (var index = 0; index < ClassID.Length; ++index)
                ClassID[index] = reader.ReadInt32();
            Image = reader.ReadString();
            nIDSet = reader.ReadInt32();
            UIDSet = reader.ReadString();
            EffectChance = reader.ReadSingle();
            LevelMin = reader.ReadInt32();
            LevelMax = reader.ReadInt32();
            Unique = reader.ReadBoolean();
            MutExID = (Enums.eEnhMutex)reader.ReadInt32();
            BuffMode = (Enums.eBuffDebuff)reader.ReadInt32();
            if (MutExID < Enums.eEnhMutex.None)
                MutExID = Enums.eEnhMutex.None;
            Effect = new Enums.sEffect[reader.ReadInt32() + 1];
            for (var index = 0; index <= Effect.Length - 1; ++index)
            {
                Effect[index].Mode = (Enums.eEffMode)reader.ReadInt32();
                Effect[index].BuffMode = (Enums.eBuffDebuff)reader.ReadInt32();
                Effect[index].Enhance.ID = reader.ReadInt32();
                Effect[index].Enhance.SubID = reader.ReadInt32();
                Effect[index].Schedule = (Enums.eSchedule)reader.ReadInt32();
                Effect[index].Multiplier = reader.ReadSingle();
                ref var local = ref Effect[index];
                Effect effect;
                if (!reader.ReadBoolean())
                {
                    effect = null;
                }
                else
                {
                    effect = new Effect(reader)
                    {
                        isEnhancementEffect = true,
                    };
                }
                local.FX = effect;
            }

            UID = reader.ReadString();
            RecipeName = reader.ReadString();
            Superior = reader.ReadBoolean();
            IsProc = reader.ReadBoolean();
            IsScalable = reader.ReadBoolean();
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

        private int _catalogStaticIndex;
        public int StaticIndex
        {
            get => _catalogStaticIndex;
            set { ThrowIfPublishedDefinition(); _catalogStaticIndex = value; }
        }

        private string _catalogName;
        public string Name
        {
            get => _catalogName;
            set { ThrowIfPublishedDefinition(); _catalogName = value; }
        }

        private string _catalogShortName;
        public string ShortName
        {
            get => _catalogShortName;
            set { ThrowIfPublishedDefinition(); _catalogShortName = value; }
        }

        private string _catalogDesc;
        public string Desc
        {
            get => _catalogDesc;
            set { ThrowIfPublishedDefinition(); _catalogDesc = value; }
        }

        private Enums.eType _catalogTypeID;
        public Enums.eType TypeID
        {
            get => _catalogTypeID;
            set { ThrowIfPublishedDefinition(); _catalogTypeID = value; }
        }

        //public Enums.eSubtype SubTypeID { get; set; }

        private int _catalogSubTypeID;
        public int SubTypeID
        {
            get => _catalogSubTypeID;
            set { ThrowIfPublishedDefinition(); _catalogSubTypeID = value; }
        }

        private int[] _catalogClassID;
        public int[] ClassID
        {
            get => _publishedRuntimeDefinition ? (int[])_catalogClassID.Clone() : _catalogClassID;
            set { ThrowIfPublishedDefinition(); _catalogClassID = value; }
        }

        private string _catalogImage;
        public string Image
        {
            get => _catalogImage;
            set { ThrowIfPublishedDefinition(); _catalogImage = value; }
        }

        private int _catalogImageIdx;
        public int ImageIdx
        {
            get => _publishedRuntimeDefinition
                ? AssetManager.GetEnhancementImageIndex(this, _catalogImageIdx)
                : _catalogImageIdx;
            set { ThrowIfPublishedDefinition(); _catalogImageIdx = value; }
        }

        private int _catalognIDSet;
        public int nIDSet
        {
            get => _catalognIDSet;
            set { ThrowIfPublishedDefinition(); _catalognIDSet = value; }
        }

        private string _catalogUIDSet;
        public string UIDSet
        {
            get => _catalogUIDSet;
            set { ThrowIfPublishedDefinition(); _catalogUIDSet = value; }
        }

        private bool _catalogIsProc;
        public bool IsProc
        {
            get => _catalogIsProc;
            set { ThrowIfPublishedDefinition(); _catalogIsProc = value; }
        }

        private bool _catalogIsScalable;
        public bool IsScalable
        {
            get => _catalogIsScalable;
            set { ThrowIfPublishedDefinition(); _catalogIsScalable = value; }
        }

        public IPower? GetPower()
        {
            // A published enhancement is a catalog definition. Its boost link and level
            // band were resolved against its own candidate database before publication.
            // In particular, a later provider switch must not rebind it through the
            // ambient DatabaseAPI.Database singleton.
            if (_publishedRuntimeDefinition)
                return _power;

            if (_power == null)
            {
                _power = DatabaseAPI.GetPowerByFullName($"Boosts.{UID}.{UID}");
            }
            else if (_power is Power existingPower &&
                     !existingPower.HasImportedBoostPolicy &&
                     DatabaseAPI.GetPowerByFullName($"Boosts.{UID}.{UID}") is Power canonicalBoostPower)
            {
                _power = canonicalBoostPower;
            }

            ApplyRuntimeLevelBand();
            return _power;
        }

        void IEnhancement.SetPower(IPower? power)
        {
            if (_publishedRuntimeDefinition)
                throw new InvalidOperationException($"Cannot change published enhancement '{UID}'.");
            _power = power;
            ApplyRuntimeLevelBand();
        }

        internal void BindRuntimeReferences(IPower? canonicalBoost, EnhancementSet? enhancementSet)
        {
            if (_publishedRuntimeDefinition)
                throw new InvalidOperationException($"Cannot rebind published enhancement '{UID}'.");

            if (_power == null)
                _power = canonicalBoost;

            if (TypeID == Enums.eType.SetO && enhancementSet != null)
            {
                LevelMin = enhancementSet.LevelMin;
                LevelMax = enhancementSet.LevelMax;
            }
        }

        internal void PublishAsRuntimeDefinition()
        {
            foreach (var effect in _catalogEffect)
                if (effect.FX is Effect concreteEffect)
                    concreteEffect.PublishAsRuntimeDefinition();
            _publishedRuntimeDefinition = true;
        }

        private void ThrowIfPublishedDefinition()
        {
            if (_publishedRuntimeDefinition)
                throw new InvalidOperationException($"Cannot edit published enhancement '{UID}'. Use an editor draft.");
        }

        //public IPower Power
        //{
        //    get
        //    {
        //    }
        //    set
        //    {
        //        this._power = value;
        //    }
        //}

        private Enums.sEffect[] _catalogEffect;
        public Enums.sEffect[] Effect
        {
            get => _publishedRuntimeDefinition ? (Enums.sEffect[])_catalogEffect.Clone() : _catalogEffect;
            set { ThrowIfPublishedDefinition(); _catalogEffect = value; }
        }

        private float _catalogEffectChance;
        public float EffectChance
        {
            get => _catalogEffectChance;
            set { ThrowIfPublishedDefinition(); _catalogEffectChance = value; }
        }

        private int _catalogLevelMin;
        public int LevelMin
        {
            get => _catalogLevelMin;
            set { ThrowIfPublishedDefinition(); _catalogLevelMin = value; }
        }

        private int _catalogLevelMax;
        public int LevelMax
        {
            get => _catalogLevelMax;
            set { ThrowIfPublishedDefinition(); _catalogLevelMax = value; }
        }

        private bool _catalogUnique;
        public bool Unique
        {
            get => _catalogUnique;
            set { ThrowIfPublishedDefinition(); _catalogUnique = value; }
        }

        private Enums.eEnhMutex _catalogMutExID;
        public Enums.eEnhMutex MutExID
        {
            get => _catalogMutExID;
            set { ThrowIfPublishedDefinition(); _catalogMutExID = value; }
        }

        private Enums.eBuffDebuff _catalogBuffMode;
        public Enums.eBuffDebuff BuffMode
        {
            get => _catalogBuffMode;
            set { ThrowIfPublishedDefinition(); _catalogBuffMode = value; }
        }

        private string _catalogRecipeName;
        public string RecipeName
        {
            get => _catalogRecipeName;
            set { ThrowIfPublishedDefinition(); _catalogRecipeName = value; }
        }

        private int _catalogRecipeIDX;
        public int RecipeIDX
        {
            get => _catalogRecipeIDX;
            set { ThrowIfPublishedDefinition(); _catalogRecipeIDX = value; }
        }

        private string _catalogUID;
        public string UID
        {
            get => _catalogUID;
            set { ThrowIfPublishedDefinition(); _catalogUID = value; }
        }

        private bool _catalogSuperior;
        public bool Superior
        {
            get => _catalogSuperior;
            set { ThrowIfPublishedDefinition(); _catalogSuperior = value; }
        }

        public float Probability
        {
            get
            {
                for (var index = 0; index < Effect.Length; index++)
                {
                    if (Effect[index].Mode == Enums.eEffMode.FX)
                    {
                        return Effect[index].FX?.Probability ?? 0;
                    }
                }

                return 0;
            }
        }

        public bool HasEnhEffect => Effect.Any(e => e.Mode == Enums.eEffMode.Enhancement);

        public bool HasPowerEffect => Effect.Any(e => e.Mode == Enums.eEffMode.FX);

        public bool IsPetSpecialEnh => GetEnhancementSet()?.GetPetSpecialEnhancement() == this;

        // public IPower? PetSpecialPower
        // {
        //     get
        //     {
        //         var set
        //     }
        // }

        public string LongName
        {
            get
            {
                var str = TypeID switch
                {
                    Enums.eType.Normal => Name,
                    Enums.eType.SpecialO => Name,
                    Enums.eType.InventO => $"Invention: {Name}",
                    Enums.eType.SetO => GetSetLongName(),
                    _ => string.Empty
                };
                return str;
            }
        }

        private string GetSetLongName()
        {
            if (nIDSet < 0 || nIDSet >= DatabaseAPI.Database.EnhancementSets.Count)
            {
                return Name;
            }

            var setName = DatabaseAPI.Database.EnhancementSets[nIDSet].DisplayName;
            if (string.IsNullOrWhiteSpace(setName) ||
                Name.StartsWith($"{setName}:", StringComparison.OrdinalIgnoreCase))
            {
                return Name;
            }

            return $"{setName}: {Name}";
        }

        public Enums.eSchedule Schedule
        {
            get
            {
                Enums.eSchedule eSchedule;
                switch (Effect.Length)
                {
                    case 1:
                        eSchedule = Effect[0].Schedule;
                        break;
                    case 0:
                        eSchedule = Enums.eSchedule.None;
                        break;
                    default:
                        var schedule = Effect[0].Schedule;
                        var flag = false;
                        for (var index = 0; index < Effect.Length; index++)
                        {
                            if (Effect[index].Schedule != schedule)
                            {
                                flag = true;
                            }
                        }

                        eSchedule = !flag ? schedule : Enums.eSchedule.Multiple;
                        break;
                }

                return eSchedule;
            }
        }

        public void StoreTo(BinaryWriter writer)
        {
            writer.Write(StaticIndex);
            writer.Write(Name);
            writer.Write(ShortName);
            writer.Write(Desc);
            writer.Write((int) TypeID);
            //writer.Write((int) SubTypeID);
            writer.Write(SubTypeID);
            writer.Write(ClassID.Length - 1);
            foreach (var c in ClassID)
            {
                writer.Write(c);
            }

            writer.Write(Image);
            writer.Write(nIDSet);
            writer.Write(UIDSet);
            writer.Write(EffectChance);
            writer.Write(LevelMin);
            writer.Write(LevelMax);
            writer.Write(Unique);
            writer.Write((int) MutExID);
            writer.Write((int) BuffMode);
            writer.Write(Effect.Length - 1);
            for (var index = 0; index < Effect.Length; index++)
            {
                writer.Write((int) Effect[index].Mode);
                writer.Write((int) Effect[index].BuffMode);
                writer.Write(Effect[index].Enhance.ID);
                writer.Write(Effect[index].Enhance.SubID);
                writer.Write((int) Effect[index].Schedule);
                writer.Write(Effect[index].Multiplier);
                if (Effect[index].FX == null)
                {
                    writer.Write(false);
                }
                else
                {
                    writer.Write(true);
                    Effect[index].FX!.StoreTo(ref writer);
                }
            }

            writer.Write(UID);
            writer.Write(RecipeName);
            writer.Write(Superior);
            writer.Write(IsProc);
            writer.Write(IsScalable);
        }

        public int GetFixedSpecialLevel(int level)
        {
            if (TypeID != Enums.eType.SpecialO) return level;

            // Defensive fallback: SpecialOs should be level 50, however we set to 49 due to display.
            int min = Math.Max(LevelMin, 49);
            int max = Math.Max(LevelMax, 49);

            // Clamp the given level to the expected SpecialO range
            return Math.Clamp(level, min, max);
        }

        public int CheckAndFixIOLevel(int level)
        {
            if (TypeID != Enums.eType.InventO && TypeID != Enums.eType.SetO)
            {
                return level - 1;
            }

            var iMax = 52;
            var iMin = 9;
            switch (TypeID)
            {
                case Enums.eType.InventO:
                    iMax = LevelMax;
                    iMin = LevelMin;
                    break;
                case Enums.eType.SetO:
                    if (nIDSet > -1 &&
                        GetPower() is Power boostPower)
                    {
                        if (boostPower.UsesPlayerLevelForBoostMath)
                        {
                            iMax = boostPower.ImportedMaxBoostLevelZeroBased ?? LevelMax;
                            iMin = LevelMin;
                        }
                        else
                        {
                            iMax = LevelMax;
                            iMin = LevelMin;
                        }
                    }
                    else
                    {
                        iMax = LevelMax;
                        iMin = LevelMin;
                    }
                    break;
            }

            if (level > iMax)
            {
                level = iMax;
            }

            if (level < iMin)
            {
                level = iMin;
            }

            if (TypeID != Enums.eType.InventO)
            {
                return level;
            }

            if (iMax > 49)
            {
                iMax = 49;
            }

            level = GranularLevelZb(level, iMin, iMax);
            return level;
        }

        public string GetSpecialName()
        {
            return DatabaseAPI.GetSpecialEnhByIndex(SubTypeID).ShortName;
            //return $"{Enum.GetName(typeof(Enums.eSubtype), (int) SubTypeID)} Origin";
        }

        public EnhancementSet? GetEnhancementSet()
        {
            if (string.IsNullOrWhiteSpace(UIDSet))
            {
                return null;
            }

            var data = DatabaseAPI.GetEnhancementSetFromEnhUid(UIDSet);
            return data;
        }

        private void ApplyRuntimeLevelBand()
        {
            if (TypeID != Enums.eType.SetO ||
                nIDSet < 0 ||
                DatabaseAPI.Database?.EnhancementSets == null ||
                nIDSet >= DatabaseAPI.Database.EnhancementSets.Count)
            {
                return;
            }

            var enhancementSet = DatabaseAPI.Database.EnhancementSets[nIDSet];
            LevelMin = enhancementSet.LevelMin;
            LevelMax = enhancementSet.LevelMax;
        }

        public static int GranularLevelZb(int iLevel, int iMin, int iMax, int iStep = 5)
        {
            ++iMin;
            ++iMax;
            ++iLevel;
            var nStep = Convert.ToSingle(iStep);
            var nLevel = Convert.ToSingle(iLevel);
            var midway = nStep / 2f;
            var extra = iLevel % nStep;
            if (extra > 0.0)
                iLevel = extra >= (double) midway
                    ? (int) (Math.Floor(nLevel / (double) nStep) * nStep + nStep)
                    : (int) (Math.Floor(nLevel / (double) nStep) * nStep);
            if (iLevel > iMax)
                iLevel = iMax;
            if (iLevel < iMin)
                iLevel = iMin;
            return iLevel - 1;
        }

        public static Enums.eSchedule GetSchedule(Enums.eEnhance iEnh, int tSub = -1)
        {
            Enums.eSchedule eSchedule;
            switch (iEnh)
            {
                case Enums.eEnhance.Defense:
                    eSchedule = Enums.eSchedule.B;
                    break;
                case Enums.eEnhance.Interrupt:
                    return Enums.eSchedule.C;
                case Enums.eEnhance.Mez:
                    return tSub <= -1 || !((tSub == 4) | (tSub == 5)) ? Enums.eSchedule.A : Enums.eSchedule.D;
                case Enums.eEnhance.Range:
                    return Enums.eSchedule.B;
                case Enums.eEnhance.Resistance:
                    return Enums.eSchedule.B;
                case Enums.eEnhance.ToHit:
                    return Enums.eSchedule.B;
                default:
                    eSchedule = Enums.eSchedule.A;
                    break;
            }

            return eSchedule;
        }

        public static float ApplyED(Enums.eSchedule iSched, float iVal)
        {
            return DatabaseAPI.GetEnhancementMathPolicy().ApplyDiversification(iSched, iVal);
        }

        public static float ApplyED(Enums.eEnhance enhanceType, float value, Enums.eBuffDebuff buffMode = Enums.eBuffDebuff.Any, int subType = -1)
        {
            return DatabaseAPI.GetEnhancementMathPolicy()
                .ApplyDiversification(GetSchedule(enhanceType, subType), value, enhanceType, subType, buffMode);
        }

        internal static EnhancementDiversificationInfo GetDiversificationInfo(
            Enums.eSchedule schedule,
            float value,
            Enums.eEnhance enhanceType = Enums.eEnhance.None,
            int subType = -1,
            Enums.eBuffDebuff buffMode = Enums.eBuffDebuff.Any)
        {
            return DatabaseAPI.GetEnhancementMathPolicy()
                .EvaluateDiversification(schedule, value, enhanceType, subType, buffMode);
        }
    }
}
