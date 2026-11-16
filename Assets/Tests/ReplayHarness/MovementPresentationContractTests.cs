using System.Reflection;
using Fragsurf.Movement;
using NUnit.Framework;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Animations;
#endif

namespace Fragsurf.ReplayHarness {
    public class MovementPresentationContractTests {
#if UNITY_EDITOR
        private const string PlayerPath = "Assets/Prefabs/Player/Player.prefab";

        [Test]
        public void PlayerPrefab_AllMovementAnimationBindingsExistWithCorrectTypes() {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            Assert.NotNull(prefab);
            CharacterRenderer renderer = prefab.GetComponentInChildren<CharacterRenderer>(true);
            Assert.NotNull(renderer);
            SerializedObject bindings = new SerializedObject(renderer);
            Animator animator = (Animator)bindings.FindProperty("animator").objectReferenceValue;
            Assert.NotNull(animator);
            AnimatorController controller = animator.runtimeAnimatorController as AnimatorController;
            Assert.NotNull(controller);
            string[] boolFields = {
                "grounded", "jumping", "crouching", "sliding", "punching",
                "meleeCharging", "meleeLunging", "parrying", "dashing"
            };
            string[] triggerFields = {
                "meleeCharge", "meleeLunge", "parry", "parrySuccess", "dash", "dashDone", "doubleJump"
            };
            void Check(string field, AnimatorControllerParameterType type) {
                string name = bindings.FindProperty(field + "ParameterName").stringValue;
                Assert.IsTrue(System.Array.Exists(controller.parameters, p => p.name == name && p.type == type),
                    $"Missing or incorrectly typed Animator binding: {field} -> {name} ({type})");
            }
            Check("speed", AnimatorControllerParameterType.Float);
            foreach (string field in boolFields) Check(field, AnimatorControllerParameterType.Bool);
            foreach (string field in triggerFields) Check(field, AnimatorControllerParameterType.Trigger);
            Assert.NotNull(bindings.FindProperty("vfxController").objectReferenceValue);
            // CharacterRenderer.Awake supports an unassigned field via same-object lookup.
            Assert.NotNull(bindings.FindProperty("soundController").objectReferenceValue as PlayerSoundController
                ?? renderer.GetComponent<PlayerSoundController>());
        }

#endif
    }
}
