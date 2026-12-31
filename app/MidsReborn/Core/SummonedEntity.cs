using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mids_Reborn.Core
{
    public class SummonedEntity
    {
        private bool _publishedRuntimeDefinition;
        private const string ActorTagsMarker = "MRB_SUMMONED_ENTITY_ACTOR_TAGS";
        private int _nClassID;
        private int _nID = -1;
        private int[] _nPowerset = Array.Empty<int>();
        private int[] _nUpgradePower = Array.Empty<int>();


        private SummonedEntity()
        {
        }

        private SummonedEntity(int nID) : this()
        {
            _nID = nID;
        }

        public SummonedEntity(BinaryReader reader) : this()
        {
            UID = reader.ReadString();
            DisplayName = reader.ReadString();
            EntityType = (Enums.eSummonEntity) reader.ReadInt32();
            ClassName = reader.ReadString();
            PowersetFullName = new string[reader.ReadInt32()];
            _nPowerset = new int[PowersetFullName.Length];
            for (var index = 0; index <= PowersetFullName.Length - 1; ++index)
                PowersetFullName[index] = reader.ReadString();
            UpgradePowerFullName = new string[reader.ReadInt32()];
            _nUpgradePower = new int[PowersetFullName.Length];
            for (var index = 0; index <= UpgradePowerFullName.Length - 1; ++index)
                UpgradePowerFullName[index] = reader.ReadString();
            TryReadActorTags(reader);
        }

        public SummonedEntity(SummonedEntity template, int? nIdOverride = null)
        {
            UID = template.UID;
            EntityType = template.EntityType;
            ClassName = template.ClassName;
            _nClassID = template._nClassID;
            DisplayName = template.DisplayName;
            _nID = nIdOverride ?? template._nID;

            PowersetFullName = template.PowersetFullName.ToArray();
            _nPowerset = template._nPowerset.ToArray();
            UpgradePowerFullName = template.UpgradePowerFullName.ToArray();
            _nUpgradePower = template._nUpgradePower.ToArray();
            ActorTags = template.ActorTags.ToList();
        }

        private string _catalogUID = string.Empty;
        public string UID
        {
            get => _catalogUID;
            set { ThrowIfPublishedDefinition(); _catalogUID = value; }
        }
        private string _catalogDisplayName = string.Empty;
        public string DisplayName
        {
            get => _catalogDisplayName;
            set { ThrowIfPublishedDefinition(); _catalogDisplayName = value; }
        }
        private string[] _catalogPowersetFullName = Array.Empty<string>();
        public string[] PowersetFullName
        {
            get => _publishedRuntimeDefinition ? (string[])_catalogPowersetFullName.Clone() : _catalogPowersetFullName;
            set { ThrowIfPublishedDefinition(); _catalogPowersetFullName = value; }
        }
        private string[] _catalogUpgradePowerFullName = Array.Empty<string>();
        public string[] UpgradePowerFullName
        {
            get => _publishedRuntimeDefinition ? (string[])_catalogUpgradePowerFullName.Clone() : _catalogUpgradePowerFullName;
            set { ThrowIfPublishedDefinition(); _catalogUpgradePowerFullName = value; }
        }
        private string _catalogClassName = string.Empty;
        public string ClassName
        {
            get => _catalogClassName;
            set { ThrowIfPublishedDefinition(); _catalogClassName = value; }
        }
        private List<string> _catalogActorTags = [];
        public List<string> ActorTags
        {
            get => _publishedRuntimeDefinition ? new List<string>(_catalogActorTags) : _catalogActorTags;
            set { ThrowIfPublishedDefinition(); _catalogActorTags = value; }
        }
        private Enums.eSummonEntity _catalogEntityType;
        public Enums.eSummonEntity EntityType
        {
            get => _catalogEntityType;
            set { ThrowIfPublishedDefinition(); _catalogEntityType = value; }
        }
        public bool IsPseudoPet => EntityType == Enums.eSummonEntity.PseudoPet;
        public bool IsRealPet => EntityType is Enums.eSummonEntity.Pet or Enums.eSummonEntity.Henchman;

        // semi-props
        // would be properties, but shouldn't be serialized, and aren't outwardly mutable
        public IReadOnlyList<int> GetNPowerset()
        {
            return _publishedRuntimeDefinition ? Array.AsReadOnly(_nPowerset) : _nPowerset;
        }

        public IReadOnlyList<int> GetNUpgradePower()
        {
            return _publishedRuntimeDefinition ? Array.AsReadOnly(_nUpgradePower) : _nUpgradePower;
        }

        internal void PublishAsRuntimeDefinition() => _publishedRuntimeDefinition = true;

        private void ThrowIfPublishedDefinition()
        {
            if (_publishedRuntimeDefinition)
                throw new InvalidOperationException($"Cannot edit published summoned entity '{UID}'. Use an editor draft.");
        }

        public int GetNId()
        {
            return _nID;
        }

        public int GetNClassId()
        {
            return _nClassID;
        }

        public Dictionary<IPower, IPower?> GetPowers()
        {
            var powersByPowerset = new Dictionary<string, List<IPower>>();
            foreach (var setString in PowersetFullName)
            {
                if (string.IsNullOrWhiteSpace(setString)) continue;

                var powerset = DatabaseAPI.GetPowersetByFullname(setString);
                if (powerset == null) continue;

                var powers = powerset.Powers
                    .Where(power => power != null && !power.FullName.Contains("PM"))
                    .ToList();

                powersByPowerset[powerset.FullName] = powers!;
            }

            var upgPowers = UpgradePowerFullName
                .Where(upgString => !string.IsNullOrWhiteSpace(upgString))
                .Select(DatabaseAPI.GetPowerByFullName)
                .OfType<IPower>()
                .ToList();

            var allPowers = new Dictionary<IPower, IPower?>();
            var powersetIndex = 0;
            foreach (var powers in powersByPowerset.Values)
            {
                foreach (var power in powers)
                {
                    var requiredUpgrade = (powersetIndex > 0 && powersetIndex - 1 < upgPowers.Count)
                        ? upgPowers[powersetIndex - 1]
                        : null;

                    allPowers[power] = requiredUpgrade;
                }
                powersetIndex++;
            }

            return allPowers;
        }

        public static SummonedEntity AddEntity()
        {
            var iEntity = new SummonedEntity();
            var num1 = 0;
            bool stop;
            do
            {
                iEntity.UID = "NewEntity_" + num1;
                stop = true;
                var num2 = DatabaseAPI.Database.Entities.Length - 1;
                for (var index = 0; index <= num2; ++index)
                    if (DatabaseAPI.Database.Entities[index].UID.ToLower() == iEntity.UID.ToLower())
                        stop = false;
                ++num1;
            } while (!stop);

            return iEntity;
        }

        /// <summary>
        /// Creates an entity without consulting or mutating the active database session.
        /// Package compilation uses this factory so a candidate provider can be compiled
        /// safely while another provider remains active.
        /// </summary>
        internal static SummonedEntity CreateDetached()
        {
            return new SummonedEntity();
        }

        public static void MatchSummonIDs(Func<string, int> nIdFromUidClass, Func<string, int> nidFromUidPowerset,
            Func<string, int> nidFromUidPower)
        {
            MatchSummonIDs(DatabaseAPI.Database, nIdFromUidClass, nidFromUidPowerset, nidFromUidPower);
        }

        internal static void MatchSummonIDs(IDatabase database, Func<string, int> nIdFromUidClass,
            Func<string, int> nidFromUidPowerset, Func<string, int> nidFromUidPower)
        {
            for (var ei = 0; ei <= database.Entities.Length - 1; ++ei)
            {
                var entity = database.Entities[ei];
                entity._nID = ei;
                entity._nClassID = nIdFromUidClass(entity.ClassName);
                entity._nPowerset = entity.PowersetFullName.Select(nidFromUidPowerset).ToArray();
                entity._nUpgradePower = entity.UpgradePowerFullName.Select(nidFromUidPower).ToArray();
            }
        }

        public bool UpdateNClassID(Func<string, int> nidFromUidClass)
        {
            var num3 = DatabaseAPI.NidFromUidClass(ClassName);
            if (num3 > -1)
                _nClassID = num3;
            return num3 > -1;
        }

        public void PAdd()
        {
            PowersetFullName = PowersetFullName.Append("Empty").ToArray();
        }

        public void PDelete(int selectedIndex)
        {
            PowersetFullName = PowersetFullName.RemoveIndex(selectedIndex);
        }

        public void StoreTo(BinaryWriter writer)
        {
            writer.Write(UID);
            writer.Write(DisplayName);
            writer.Write((int) EntityType);
            writer.Write(ClassName);
            writer.Write(PowersetFullName.Length);
            for (var index = 0; index <= PowersetFullName.Length - 1; ++index)
                writer.Write(PowersetFullName[index]);
            writer.Write(UpgradePowerFullName.Length);
            for (var index = 0; index <= UpgradePowerFullName.Length - 1; ++index)
                writer.Write(UpgradePowerFullName[index]);
            StoreActorTags(writer);
        }

        private void StoreActorTags(BinaryWriter writer)
        {
            var tags = ActorTags
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            writer.Write(ActorTagsMarker);
            writer.Write(tags.Length);
            foreach (var tag in tags)
            {
                writer.Write(tag);
            }
        }

        private void TryReadActorTags(BinaryReader reader)
        {
            if (!reader.BaseStream.CanSeek)
            {
                return;
            }

            var position = reader.BaseStream.Position;
            try
            {
                if (!string.Equals(reader.ReadString(), ActorTagsMarker, StringComparison.Ordinal))
                {
                    reader.BaseStream.Position = position;
                    return;
                }

                var count = reader.ReadInt32();
                var tags = new List<string>(Math.Max(0, count));
                for (var index = 0; index < count; index++)
                {
                    var tag = reader.ReadString();
                    if (string.IsNullOrWhiteSpace(tag) ||
                        tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    tags.Add(tag);
                }

                tags.Sort(StringComparer.OrdinalIgnoreCase);
                ActorTags = tags;
            }
            catch
            {
                reader.BaseStream.Position = position;
                ActorTags = [];
            }
        }

        public static void Parse(int index, string powersetFullName, string displayName, string uidEntity)
        {
            if (index < 0)
            {
                var database = DatabaseAPI.Database;
                database.Entities = database.Entities.Append(
                    new SummonedEntity(database.Entities.Length)
                    {
                        UID = uidEntity
                    }).ToArray();
                index = database.Entities.Length - 1;
            }

            var entity1 = DatabaseAPI.Database.Entities[index];
            entity1.DisplayName = displayName;
            entity1.ClassName = "Class_Minion_Pets";
            entity1._nClassID = DatabaseAPI.NidFromUidClass(entity1.ClassName);
            entity1.EntityType = Enums.eSummonEntity.Pet;
            entity1.PowersetFullName = new string[1];
            entity1._nPowerset = new int[1];
            entity1.PowersetFullName[0] = powersetFullName;
            entity1._nPowerset[0] = DatabaseAPI.NidFromUidPowerset(entity1.PowersetFullName[0]);
            entity1.UpgradePowerFullName = Array.Empty<string>();
            entity1._nUpgradePower = Array.Empty<int>();
        }

        public void UGAdd()
        {
            UpgradePowerFullName = UpgradePowerFullName.Append("Empty").ToArray();
        }

        public void UGDelete(int selectedIndex)
        {
            UpgradePowerFullName = UpgradePowerFullName.RemoveIndex(selectedIndex);
        }
    }
}
