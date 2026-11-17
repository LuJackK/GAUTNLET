using UnityEditor;
using UnityEngine;

// GAUNTLET > Blockout > Add Sloped Ring. All sizes are in cells (0.8128 m).
public class BlockoutRingWindow : EditorWindow {
    private float _innerRadius = 8f;
    private float _width = 4f;
    private float _innerHeight = 0f;
    private float _outerHeight = 2f;
    private int _segments = 32;

    private void OnGUI() {
        EditorGUILayout.HelpBox("Sizes are in cells (1 cell = 0.8128 m). The top slopes from the inner edge to the outer edge. " +
                                "Outer higher than inner is a bowl or banked track; inner higher is a mound.", MessageType.None);
        _innerRadius = Mathf.Max(0f, EditorGUILayout.FloatField("Inner radius", _innerRadius));
        _width = Mathf.Max(0.25f, EditorGUILayout.FloatField("Width", _width));
        _innerHeight = Mathf.Max(0f, EditorGUILayout.FloatField("Inner edge height", _innerHeight));
        _outerHeight = Mathf.Max(0f, EditorGUILayout.FloatField("Outer edge height", _outerHeight));
        _segments = EditorGUILayout.IntSlider("Segments", _segments, 8, 96);

        float angle = Mathf.Atan2(Mathf.Abs(_outerHeight - _innerHeight), _width) * Mathf.Rad2Deg;
        string note = angle > 60.9f ? "too steep to stand on (limit 60.9)" : angle >= 8f ? "walkable, slides accelerate downhill" : "walkable, too shallow to count as a slope for slides";
        EditorGUILayout.LabelField("Slope", $"{angle:0.0} degrees: {note}");
        EditorGUILayout.LabelField("Outer diameter", $"{(_innerRadius + _width) * 2f * BlockoutKit.Cell:0.0} m");

        if (GUILayout.Button("Create at scene view centre"))
            BlockoutKit.PlaceRing(_innerRadius, _width, _innerHeight, _outerHeight, _segments);
    }
}
