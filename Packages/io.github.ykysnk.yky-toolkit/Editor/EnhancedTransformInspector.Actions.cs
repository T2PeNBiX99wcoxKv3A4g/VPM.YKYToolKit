using io.github.ykysnk.utils.Editor;
using io.github.ykysnk.utils.Editor.UIElements;
using io.github.ykysnk.utils.Extensions;
using io.github.ykysnk.utils.NonUdon;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Random = UnityEngine.Random;

namespace io.github.ykysnk.ykyToolkit.Editor
{
    public partial class EnhancedTransformInspector
    {
        private void BuildRowActions(Parts parts)
        {
            var theTarget = parts.Target;
            var exData = parts.Settings;
            var positionField = parts.Position;
            var rotationField = parts.Rotation;
            var scaleField = parts.Scale;
            var globalPositionField = parts.GlobalPosition;
            var globalRotationField = parts.GlobalRotation;
            var lossyScaleField = parts.LossyScale;

            var resetLocalAllButton = parts.Tree.Q<IconButton>("resetLocalAll");
            resetLocalAllButton.style.backgroundImage = Vector3FieldExtra.ResetIcon;
            resetLocalAllButton.clicked += () =>
            {
                ResetLocalPosition();
                ResetLocalRotation();
                ResetLocalScale(parts);
            };

            var resetGlobalAllButton = parts.Tree.Q<IconButton>("resetGlobalAll");
            resetGlobalAllButton.style.backgroundImage = Vector3FieldExtra.ResetIcon;
            resetGlobalAllButton.clicked += () =>
            {
                ResetGlobalPosition();
                ResetGlobalRotation();
                ResetGlobalScale(parts);
            };

            var randomLocalAllButton = parts.Tree.Q<IconButton>("randomLocalAll");
            randomLocalAllButton.style.backgroundImage = Vector3FieldExtra.RandomIcon;
            randomLocalAllButton.clicked += () =>
            {
                RandomLocalPosition();
                RandomLocalRotation();
                RandomLocalScale();
            };

            var randomGlobalAllButton = parts.Tree.Q<IconButton>("randomGlobalAll");
            randomGlobalAllButton.style.backgroundImage = Vector3FieldExtra.RandomIcon;
            randomGlobalAllButton.clicked += () =>
            {
                RandomGlobalPosition();
                RandomGlobalRotation();
                RandomGlobalScale();
            };

            var copyLocalAllButton = parts.Tree.Q<IconButton>("copyLocalAll");
            copyLocalAllButton.clicked += () =>
            {
                if (theTarget == null) return;
                var data = new PRSData(theTarget.localPosition, theTarget.localEulerAngles, theTarget.localScale);
                if (!JsonUtils.TryToJson(data, out var json, out _)) return;
                EditorGUIUtility.systemCopyBuffer = json;
            };

            var pasteLocalAllButton = parts.Tree.Q<IconButton>("pasteLocalAll");
            pasteLocalAllButton.clicked += () =>
            {
                if (!TryParsePRSData(EditorGUIUtility.systemCopyBuffer, out var data)) return;
                ApplyToTargets(t =>
                {
                    ApplyVector3WhenChanged(t.localPosition, data.position, v => t.localPosition = v);
                    ApplyVector3WhenChanged(t.localEulerAngles, data.eulerAngles, v =>
                    {
                        t.localEulerAngles = v;
                        EulerRotation.RefreshHint(t);
                    });
                    ApplyVector3WhenChanged(t.localScale, data.scale, v => t.localScale = v);
                }, "Paste Local Transform");
                positionField.value = data.position;
                rotationField.value = data.eulerAngles;
                scaleField.value = data.scale;
            };

            var copyGlobalAllButton = parts.Tree.Q<IconButton>("copyGlobalAll");
            copyGlobalAllButton.clicked += () =>
            {
                if (theTarget == null) return;
                var data = new PRSData(theTarget.position, theTarget.eulerAngles, theTarget.lossyScale);
                if (!JsonUtils.TryToJson(data, out var json, out _)) return;
                EditorGUIUtility.systemCopyBuffer = json;
            };

            var pasteGlobalAllButton = parts.Tree.Q<IconButton>("pasteGlobalAll");
            pasteGlobalAllButton.clicked += () =>
            {
                if (!TryParsePRSData(EditorGUIUtility.systemCopyBuffer, out var data)) return;
                ApplyToTargets(t =>
                {
                    ApplyVector3WhenChanged(t.position, data.position, v => t.position = v);
                    ApplyVector3WhenChanged(t.eulerAngles, data.eulerAngles, v =>
                    {
                        t.eulerAngles = v;
                        EulerRotation.RefreshHint(t);
                    });
                    ApplyVector3WhenChanged(t.lossyScale, data.scale, t.SetLossyScale);
                }, "Paste Global Transform");
                globalPositionField.value = data.position;
                globalRotationField.value = data.eulerAngles;
                lossyScaleField.value = data.scale;
            };

            pasteLocalAllButton.schedule.Execute(() =>
            {
                var canBePaste = !exData.lockTransform && TryParsePRSData(EditorGUIUtility.systemCopyBuffer, out _);
                pasteLocalAllButton.SetEnabled(canBePaste);
                pasteGlobalAllButton.SetEnabled(canBePaste);
            }).Every(100);
        }

        private void ResetLocalPosition()
        {
            ApplyToTargets(t => ApplyVector3WhenChanged(t.localPosition, Vector3.zero, v => t.localPosition = v),
                "Reset Local Position");
            RefreshTransformFields();
        }

        private void ResetLocalRotation()
        {
            ApplyToTargets(t => EulerRotation.SetLocal(t, Vector3.zero), "Reset Local Rotation");
            RefreshTransformFields();
        }

        private void ResetLocalScale(Parts parts)
        {
            if (parts.Scale.LinkButton.value)
                parts.Scale.LinkButton.value = false;
            ApplyToTargets(t => ApplyVector3WhenChanged(t.localScale, Vector3.one, v => t.localScale = v),
                "Reset Local Scale");
            RefreshTransformFields();
        }

        private void ResetGlobalPosition()
        {
            ApplyToTargets(t => ApplyVector3WhenChanged(t.position, Vector3.zero, v => t.position = v),
                "Reset World Position");
            RefreshTransformFields();
        }

        private void ResetGlobalRotation()
        {
            ApplyToTargets(t => EulerRotation.SetWorld(t, Vector3.zero), "Reset World Rotation");
            RefreshTransformFields();
        }

        private void ResetGlobalScale(Parts parts)
        {
            if (parts.LossyScale.LinkButton.value)
                parts.LossyScale.LinkButton.value = false;
            ApplyToTargets(t => ApplyVector3WhenChanged(t.lossyScale, Vector3.one, t.SetLossyScale),
                "Reset World Scale");
            RefreshTransformFields();
        }

        private void RandomLocalPosition()
        {
            var randomVector = (Random.insideUnitSphere * 10).Clean();
            ApplyToTargets(t => t.localPosition += randomVector, "Random Local Position");
            RefreshTransformFields();
        }

        private void RandomLocalRotation()
        {
            var randomVector = (Random.insideUnitSphere * 360).Clean();
            ApplyToTargets(t => EulerRotation.SetLocal(t, randomVector), "Random Local Rotation");
            RefreshTransformFields();
        }

        private void RandomLocalScale()
        {
            var randomVector = (Random.insideUnitSphere * 2).Clean();
            ApplyToTargets(t => t.localScale += randomVector, "Random Local Scale");
            RefreshTransformFields();
        }

        private void RandomGlobalPosition()
        {
            var randomVector = (Random.insideUnitSphere * 10).Clean();
            ApplyToTargets(t => t.position += randomVector, "Random World Position");
            RefreshTransformFields();
        }

        private void RandomGlobalRotation()
        {
            var randomVector = (Random.insideUnitSphere * 360).Clean();
            ApplyToTargets(t => EulerRotation.SetWorld(t, randomVector), "Random World Rotation");
            RefreshTransformFields();
        }

        private void RandomGlobalScale()
        {
            var randomVector = (Random.insideUnitSphere * 2).Clean();
            ApplyToTargets(t => t.SetLossyScale(t.lossyScale + randomVector), "Random World Scale");
            RefreshTransformFields();
        }
    }
}
