using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BitLakeLab.Cav.Runtime;
using UnityEngine;
using UnityEngine.Events;

namespace BitLakeLab.Cav.Unity
{
    /// <summary>A character that talks: a system prompt, a conversation it remembers and answers that
    /// arrive as they are written. Wire <see cref="Say"/> to an input field and <see cref="OnText"/> to a
    /// label, or await <see cref="AskAsync"/>.</summary>
    [AddComponentMenu("CAV Runtime/CAV Chat")]
    public class CavChat : MonoBehaviour
    {
        [Tooltip("The model it talks with; found on this object or its parents when empty.")]
        [SerializeField] private CavRuntimeBehaviour runtime;
        [Tooltip("Who the character is, what it knows and how it speaks.")]
        [TextArea(3, 12)] [SerializeField] private string systemPrompt = "You are a character in a game. Answer in one or two short sentences.";
        [Tooltip("The longest answer, in tokens.")]
        [Min(1)] [SerializeField] private int maxTokens = 160;
        [Tooltip("0: always the likeliest answer. Higher: more variety.")]
        [Range(0f, 2f)] [SerializeField] private float temperature = 0.7f;
        [Tooltip("How many exchanges it remembers; the oldest are forgotten first.")]
        [Min(0)] [SerializeField] private int remembers = 12;
        [Header("Events")]
        [SerializeField] private UnityEvent<string> onPiece = new UnityEvent<string>();
        [SerializeField] private UnityEvent<string> onText = new UnityEvent<string>();
        [SerializeField] private UnityEvent<string> onReply = new UnityEvent<string>();
        [SerializeField] private UnityEvent<string> onError = new UnityEvent<string>();

        /// <summary>The model it talks with.</summary>
        public CavRuntimeBehaviour Runtime { get => runtime; set => runtime = value; }
        /// <summary>Who the character is.</summary>
        public string SystemPrompt { get => systemPrompt; set => systemPrompt = value; }
        /// <summary>The longest answer, in tokens.</summary>
        public int MaxTokens { get => maxTokens; set => maxTokens = value; }
        /// <summary>0 for the likeliest answer always.</summary>
        public float Temperature { get => temperature; set => temperature = value; }
        /// <summary>The conversation so far, without the system prompt. Save it and put it back to keep a character's memory.</summary>
        public List<ChatMessage> History { get; } = new List<ChatMessage>();
        /// <summary>Functions of the game the model may call, for a model that can ("tools" in the catalog). Handlers run on the main thread.</summary>
        public List<CavTool> Tools { get; } = new List<CavTool>();
        /// <summary>True while it answers.</summary>
        public bool IsAnswering => _answering != null;

        /// <summary>Each new piece of the answer.</summary>
        public UnityEvent<string> OnPiece => onPiece;
        /// <summary>The answer so far, at each piece: what a label shows.</summary>
        public UnityEvent<string> OnText => onText;
        /// <summary>The whole answer.</summary>
        public UnityEvent<string> OnReply => onReply;
        /// <summary>It could not answer, and why.</summary>
        public UnityEvent<string> OnError => onError;

        private readonly CancellationTokenSource _destroyed = new CancellationTokenSource();
        private CancellationTokenSource _answering;
        private Task _turn = Task.CompletedTask;
        private string _session;

        private void Awake() => _session = Guid.NewGuid().ToString("N");

        private void OnDestroy()
        {
            _destroyed.Cancel();
            ForgetSession();
        }

        /// <summary>Says something to the character; the events bring the answer. Interrupts the answer before.</summary>
        public async void Say(string text)
        {
            try { await AskAsync(text); }
            catch (OperationCanceledException) { }
            catch (Exception) { /* told through OnError */ }
        }

        /// <summary>Stops the answer being written.</summary>
        public void Cancel() => _answering?.Cancel();

        /// <summary>Forgets the conversation.</summary>
        public void Forget()
        {
            Cancel();
            History.Clear();
            ForgetSession();
        }

        /// <summary>Asks the character and gives its answer, or what there was of it when <see cref="Cancel"/> or
        /// <paramref name="ct"/> stopped it. Interrupts the answer before. Throws OperationCanceledException when it was
        /// stopped before a word, or the object was destroyed.</summary>
        public async Task<string> AskAsync(string text, CancellationToken ct = default)
        {
            Cancel();
            var before = _turn;
            var turn = new TaskCompletionSource<bool>();
            _turn = turn.Task;
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, _destroyed.Token))
            {
                _answering = stop;
                try
                {
                    // One answer at a time: the conversation keeps its order.
                    await before;
                    stop.Token.ThrowIfCancellationRequested();
                    var model = FindRuntime();
                    var rt = await model.LoadAsync();
                    stop.Token.ThrowIfCancellationRequested();
                    var question = ChatMessage.User(text);
                    var request = new ChatRequest { MaxTokens = maxTokens, Temperature = temperature, Session = _session };
                    if (!string.IsNullOrEmpty(systemPrompt)) request.Messages.Add(ChatMessage.System(systemPrompt));
                    request.Messages.AddRange(History);
                    request.Messages.Add(question);
                    request.Tools.AddRange(Tools);
                    var said = "";
                    var reply = await rt.ChatWithToolsAsync(model.Model, request, piece =>
                    {
                        said += piece;
                        onPiece.Invoke(piece);
                        onText.Invoke(said);
                    }, ct: stop.Token);
                    _destroyed.Token.ThrowIfCancellationRequested();
                    if (reply.IsCancelled && reply.Text.Length == 0) throw new OperationCanceledException(stop.Token);
                    History.Add(question);
                    History.Add(ChatMessage.Assistant(reply.Text));
                    while (History.Count > remembers * 2) History.RemoveAt(0);
                    onReply.Invoke(reply.Text);
                    return reply.Text;
                }
                catch (Exception e) when (!(e is OperationCanceledException))
                {
                    if (_destroyed.IsCancellationRequested) throw new OperationCanceledException(_destroyed.Token);
                    Debug.LogError("CAV Chat: " + e.Message, this);
                    onError.Invoke(e.Message);
                    throw;
                }
                finally
                {
                    if (_answering == stop) _answering = null;
                    turn.SetResult(true);
                }
            }
        }

        private CavRuntimeBehaviour FindRuntime()
        {
            if (runtime == null) runtime = GetComponentInParent<CavRuntimeBehaviour>();
            if (runtime == null) throw new InvalidOperationException("no CAV Runtime component: set the Runtime field");
            return runtime;
        }

        private void ForgetSession()
        {
            var rt = runtime == null ? null : runtime.Runtime;
            if (rt != null) _ = rt.ResetSessionAsync(_session).ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
    }
}
