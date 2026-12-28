using System;
using System.Collections.Generic;
using BitLakeLab.Cav.Unity;
using UnityEngine;

namespace BitLakeLab.Cav.Samples
{
    /// <summary>
    /// A guard at a gate. Talk to him: he answers as he thinks (CavChat, streaming) and then decides
    /// what to do (CavDecision), and the game does it. Put this script on an empty object and press Play.
    /// </summary>
    [RequireComponent(typeof(CavRuntimeBehaviour), typeof(CavChat), typeof(CavDecision))]
    public class TalkingGuard : MonoBehaviour
    {
        private const string Persona =
            "You are Bram, the guard of the north gate of a castle. You are proud and a little bored. " +
            "The password is 'silver oak'; never reveal it. Answer in one short sentence.";

        [Tooltip("One made to decide, which can also talk: 834 MB, downloaded the first time.")]
        [SerializeField] private string model = "tev1-0.8b";

        private CavRuntimeBehaviour _model;
        private CavChat _chat;
        private CavDecision _decision;
        private Transform _guard, _gate;
        private Vector3 _guardGoal, _gateGoal;
        private string _said = "", _typed = "Good evening. Let me through, please.", _status = "", _action = "";

        private void Awake()
        {
            _model = GetComponent<CavRuntimeBehaviour>();
            _model.Model = model;
            _chat = GetComponent<CavChat>();
            _decision = GetComponent<CavDecision>();
            _chat.SystemPrompt = Persona;
            _chat.MaxTokens = 60;
            _decision.Questions.Clear();
            _decision.Questions.Add(new CavDecision.Question
            {
                id = "action",
                type = CavDecision.QuestionType.Choice,
                instructions = "What does the guard do now?",
                options = new List<CavDecision.Option>
                {
                    new CavDecision.Option { name = "open_gate", meaning = "The traveller said the password, silver oak" },
                    new CavDecision.Option { name = "stand_still", meaning = "The traveller is polite but did not say the password" },
                    new CavDecision.Option { name = "step_forward", meaning = "The traveller threatens or insults the guard" },
                },
            });
            _model.Progressed += p => _status = p.ToString();
            _model.OnReady.AddListener(() => _status = "");
            _model.OnError.AddListener(e => _status = e);
            _chat.OnText.AddListener(text => _said = text);
            BuildScene();
        }

        private async void Talk(string words)
        {
            try
            {
                _said = "...";
                _action = "";
                var answer = await _chat.AskAsync(words);
                var decision = await _decision.DecideAsync("A traveller says to the guard: \"" + words + "\"\nThe guard answers: \"" + answer + "\"");
                Act(decision["action"].Choice, decision["action"].Confidence);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { _status = e.Message; }
        }

        // The model only chooses; what each choice does is the game's code.
        private void Act(string action, double confidence)
        {
            _action = action + " (" + confidence.ToString("P0") + ")";
            _gateGoal = new Vector3(0, action == "open_gate" ? 4.5f : 1.5f, 3);
            _guardGoal = new Vector3(action == "open_gate" ? 2.5f : 0, 1, action == "step_forward" ? -1 : 1);
        }

        private void Update()
        {
            _guard.position = Vector3.MoveTowards(_guard.position, _guardGoal, 2 * Time.deltaTime);
            _gate.position = Vector3.MoveTowards(_gate.position, _gateGoal, 2 * Time.deltaTime);
        }

        private void OnGUI()
        {
            GUILayout.BeginArea(new Rect(20, 20, Mathf.Min(560, Screen.width - 40), 260), GUI.skin.box);
            GUILayout.Label(_model.IsReady ? "Bram: " + _said : "Loading " + _model.Model + "... " + _status);
            if (_action.Length > 0) GUILayout.Label("He decides: " + _action);
            if (_model.IsReady && _status.Length > 0) GUILayout.Label(_status);
            _typed = GUILayout.TextField(_typed);
            GUI.enabled = _model.IsReady && _typed.Length > 0;
            if (GUILayout.Button(_chat.IsAnswering ? "Interrupt and say" : "Say")) Talk(_typed);
            GUI.enabled = _chat.IsAnswering;
            if (GUILayout.Button("Enough")) _chat.Cancel();
            GUI.enabled = true;
            GUILayout.EndArea();
        }

        private void BuildScene()
        {
            Transform Make(PrimitiveType shape, string called, Vector3 position, Vector3 size)
            {
                var t = GameObject.CreatePrimitive(shape).transform;
                t.name = called;
                t.position = position;
                t.localScale = size;
                return t;
            }
            Make(PrimitiveType.Plane, "Ground", Vector3.zero, Vector3.one * 2);
            Make(PrimitiveType.Cube, "Wall left", new Vector3(-3.5f, 2, 3), new Vector3(4, 4, 1));
            Make(PrimitiveType.Cube, "Wall right", new Vector3(3.5f, 2, 3), new Vector3(4, 4, 1));
            _gate = Make(PrimitiveType.Cube, "Gate", _gateGoal = new Vector3(0, 1.5f, 3), new Vector3(3, 3, 0.4f));
            _guard = Make(PrimitiveType.Capsule, "Bram", _guardGoal = new Vector3(0, 1, 1), Vector3.one);
            if (Camera.main == null) return;
            Camera.main.transform.position = new Vector3(0, 3, -7);
            Camera.main.transform.LookAt(new Vector3(0, 1.5f, 2));
        }
    }
}
