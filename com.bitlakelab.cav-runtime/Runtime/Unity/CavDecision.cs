using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BitLakeLab.Cav.Runtime;
using UnityEngine;
using UnityEngine.Events;

namespace BitLakeLab.Cav.Unity
{
    /// <summary>A character that decides: typed questions about a state of the game, answered with a
    /// probability for each option and never with anything else.</summary>
    [AddComponentMenu("CAV Runtime/CAV Decision")]
    public class CavDecision : MonoBehaviour
    {
        /// <summary>What a question asks for.</summary>
        public enum QuestionType
        {
            /// <summary>One of the options.</summary>
            Choice,
            /// <summary>Whether it is true.</summary>
            YesNo,
            /// <summary>A place on a scale: the options are its levels, the lowest first.</summary>
            Score,
        }

        /// <summary>An option of a question.</summary>
        [Serializable]
        public class Option
        {
            [Tooltip("What the game gets back.")]
            public string name;
            [Tooltip("What it means, for the model. May be empty.")]
            public string meaning;
        }

        /// <summary>A question.</summary>
        [Serializable]
        public class Question
        {
            [Tooltip("The question's name in the answers.")]
            public string id = "action";
            public QuestionType type;
            [TextArea] public string instructions = "What does the character do?";
            public List<Option> options = new List<Option>();
        }

        [Tooltip("The model it decides with; found on this object or its parents when empty.")]
        [SerializeField] private CavRuntimeBehaviour runtime;
        [SerializeField] private List<Question> questions = new List<Question> { new Question() };
        [Header("Events")]
        [Tooltip("For each question: its id and its answer (an option, true or false, or a number).")]
        [SerializeField] private UnityEvent<string, string> onAnswer = new UnityEvent<string, string>();
        [SerializeField] private UnityEvent<string> onError = new UnityEvent<string>();

        /// <summary>The model it decides with.</summary>
        public CavRuntimeBehaviour Runtime { get => runtime; set => runtime = value; }
        /// <summary>The questions.</summary>
        public List<Question> Questions => questions;
        /// <summary>Each answer: the question's id, and the option, "true" or "false", or the number.</summary>
        public UnityEvent<string, string> OnAnswer => onAnswer;
        /// <summary>It could not decide, and why.</summary>
        public UnityEvent<string> OnError => onError;

        /// <summary>Decides about this state; the events bring the answers.</summary>
        public async void Decide(string state)
        {
            try { await DecideAsync(state); }
            catch (Exception) { /* told through OnError */ }
        }

        /// <summary>Answers the questions about this state. Throws OperationCanceledException when the object was destroyed meanwhile.</summary>
        public async Task<DecisionResult> DecideAsync(string state)
        {
            try
            {
                if (runtime == null) runtime = GetComponentInParent<CavRuntimeBehaviour>();
                if (runtime == null) throw new InvalidOperationException("no CAV Runtime component: set the Runtime field");
                var request = Request(state);
                var rt = await runtime.LoadAsync();
                var result = await rt.DecideAsync(runtime.Model, request);
                if (this == null) throw new OperationCanceledException();
                foreach (var a in result.Answers) onAnswer.Invoke(a.Key, a.Value.ToString());
                return result;
            }
            catch (Exception e) when (!(e is OperationCanceledException))
            {
                // "null" is what Unity makes of a destroyed object.
                if (this == null) throw new OperationCanceledException();
                Debug.LogError("CAV Decision: " + e.Message, this);
                onError.Invoke(e.Message);
                throw;
            }
        }

        /// <summary>The request the questions make for this state.</summary>
        public DecisionRequest Request(string state)
        {
            var request = new DecisionRequest(state);
            foreach (var q in questions)
                switch (q.type)
                {
                    case QuestionType.YesNo: request.Noul(q.id, q.instructions); break;
                    case QuestionType.Score:
                        request.Score(q.id, q.instructions, q.options.Select(o => string.IsNullOrEmpty(o.meaning) ? o.name : o.meaning).ToArray());
                        break;
                    default:
                        request.Choice(q.id, q.instructions, q.options.Select(o => new KeyValuePair<string, string>(o.name, o.meaning)));
                        break;
                }
            return request;
        }
    }
}
