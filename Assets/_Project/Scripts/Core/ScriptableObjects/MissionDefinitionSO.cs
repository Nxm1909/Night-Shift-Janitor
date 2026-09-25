using UnityEngine;
using System;
using NUnit.Framework;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay;

namespace NightShiftJanitor.Core
{
    [CreateAssetMenu(menuName = "Mission/Mission Definition")]
    public class MissionDefinitionSO : ScriptableObject
    {
        public string missionId;
        public string missionName;
        public List<MissionObjectiveDefinition> objectives;
    }
}
