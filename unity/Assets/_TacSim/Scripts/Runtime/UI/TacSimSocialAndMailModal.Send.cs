using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// How the words of the letter, of a line on a channel and of a new channel go out. They stay in their boxes until the game has them.
    /// </summary>
    public sealed partial class TacSimSocialAndMailModal
    {
        internal const string LetterOnItsWay = "The letter is on its way...";
        internal const string LetterRefused = "The game did not take the letter. Its answer stands below, and your words stay here.";
        internal const string LetterNotSent = "Nothing was sent, and your words stay here.";
        internal const string LetterUnsure = "The letter may have gone out. CHECK SENT looks for it and sends nothing.";
        internal const string LineUnsure = "No answer from the game. Your words stay in the box. They may have gone out already.";
        private const string SendLetterLabel = "SEND IC MAIL", CheckSentLabel = "CHECK SENT";

        /// <summary>Why nothing can be sent now, or null.</summary>
        internal Func<string> WhyNothingGoes { get; set; } = () => null;

        // ---- The letter ---------------------------------------------------------------------------------------

        private enum LetterStep
        {
            None,
            /// <summary>The folder SENT is read, so that a letter in it from before is not taken for this one. Nothing went out yet.</summary>
            Looks,
            /// <summary>The command went out.</summary>
            Went
        }

        private Text _mailStatusText;
        private Button _mailSendBtn;
        /// <summary>
        /// The folder SENT of the player. The server says of a letter neither yes nor no in a way that a client may read: it answers with a
        /// line of words. But it puts each letter that it takes in there with the command that brought it.
        /// </summary>
        private readonly PortFeedPane _sentFolder = new PortFeedPane(TacSimMailLetter.Feed, PortFeedStore.WholeFrame);
        private static readonly JsonNode SentParams = FolderParams("sent");
        private LetterStep _letterStep;
        private (string To, string Subject, string Body, string Command) _letter;
        /// <summary>Who wrote it. It never goes out as a letter of another character.</summary>
        private string _letterOfWhom;
        private List<string> _sentBefore = new List<string>();
        /// <summary>The request for the folder that had failed before the last one was asked for.</summary>
        private int _folderFailedThen;

        internal string LetterStatusForTests => _mailStatusText.text;
        internal Button LetterButtonForTests => _mailSendBtn;
        internal (InputField To, InputField Subject, InputField Body) LetterBoxesForTests => (_mailToInput, _mailSubjInput, _mailBodyInput);

        private static JsonNode FolderParams(string folder)
        {
            var asks = JsonNode.NewObject();
            asks["folder"] = JsonNode.FromString(folder);
            return asks;
        }

        private PortSectionView SentFolder => _sentFolder.View(PortFeedStore.WholeFrame);

        /// <summary>The last request for the folder brought nothing, so nobody knows what is in it now.</summary>
        private bool FolderFailed => SentFolder.State == PortSectionState.NotHere || SentFolder.Trouble != null && SentFolder.FailedAsk != _folderFailedThen;

        /// <summary>Puts the letter of the form on its way. While nobody knows what became of the last one, it only looks for that one.</summary>
        public void SubmitQuickMail()
        {
            if (WhyNothingGoes() is { } why)
            {
                SayOfLetter(why, isTrouble: true);
                return;
            }
            if (_letterStep != LetterStep.None)
            {
                if (FolderFailed) ReadSentFolder();
                return;
            }
            var (to, subject, body) = (_mailToInput.text, _mailSubjInput.text, _mailBodyInput.text);
            if (!TryBuildQuickMailCommand(to, subject, body, out string command, out string error))
            {
                SayOfLetter(error, isTrouble: true);
                return;
            }
            _letter = (to, subject, body, command);
            _letterOfWhom = _ws?.ActiveCharacter?.Id;
            _letterStep = LetterStep.Looks;
            _sentFolder.Show(_ws?.PortFeeds, SentParams);
            ReadSentFolder();
        }

        private void ReadSentFolder()
        {
            _folderFailedThen = SentFolder.FailedAsk;
            _sentFolder.Refresh();
            SayOfLetter(LetterOnItsWay, isTrouble: false);
        }

        /// <summary>
        /// Goes on with the letter when the folder has been read. It also runs while the window is closed, so that a letter that was sent goes
        /// out, and is not left lying until the player comes back.
        /// </summary>
        private void FollowLetter()
        {
            KeepWordsOfOneCharacter();
            // While nobody plays it waits with its words, and the button goes on to look for it when the character is back.
            if (_letterStep == LetterStep.None || _ws?.ActiveCharacter == null) return;
            if (_ws.ActiveCharacter.Id != _letterOfWhom)
            {
                ForgetLetter();
                return;
            }
            var view = SentFolder;
            if (FolderFailed)
            {
                string trouble = view.Trouble ?? view.Notice;
                if (_letterStep == LetterStep.Looks) EndLetter($"{trouble} {LetterNotSent}", isTrouble: true);
                else SayOfLetter($"{trouble} {LetterUnsure}", isTrouble: true);
                return;
            }
            // After a new login it is asked for again by itself.
            if (view.Data == null || view.Old)
            {
                SayOfLetter(LetterOnItsWay, isTrouble: false);
                return;
            }
            var letters = LettersIn(view.Data);
            if (_letterStep == LetterStep.Looks)
            {
                if (WhyNothingGoes() is { } why)
                {
                    EndLetter($"{why} {LetterNotSent}", isTrouble: true);
                    return;
                }
                _sentBefore = letters;
                _letterStep = LetterStep.Went;
                Act(_letter.Command);
                ReadSentFolder();
                return;
            }
            if (letters.All(_sentBefore.Contains))
            {
                EndLetter(LetterRefused, isTrouble: true);
                return;
            }
            if (_mailSubjInput.text == _letter.Subject && _mailBodyInput.text == _letter.Body) _mailSubjInput.text = _mailBodyInput.text = string.Empty;
            EndLetter($"The letter to {_letter.To.Trim()} is in your folder SENT.", isTrouble: false);
            OnRefreshMailRequested?.Invoke(_activeMailFolder);
        }

        /// <summary>
        /// The letters of the folder by their numbers. The frame has only a first part of a long folder, and the newest letter is not in that,
        /// so the places up to the number of all letters count too.
        /// </summary>
        private static List<string> LettersIn(JsonNode frame)
        {
            var letters = (frame["entries"].AsArray() ?? new List<JsonNode>()).ConvertAll(entry => $"id {entry.Long("id")}");
            letters.AddRange(Enumerable.Range(1, Mathf.Max(0, frame.Int("total", 0))).Select(place => $"place {place}"));
            return letters;
        }

        private void EndLetter(string words, bool isTrouble)
        {
            _letterStep = LetterStep.None;
            _sentFolder.Close();
            SayOfLetter(words, isTrouble);
        }

        private void ForgetLetter() => EndLetter(string.Empty, isTrouble: false);

        private void SayOfLetter(string words, bool isTrouble)
        {
            _mailStatusText.text = words;
            _mailStatusText.color = isTrouble ? new Color(1f, 0.60f, 0.54f) : new Color(0.50f, 0.96f, 0.76f);
            bool unsure = _letterStep == LetterStep.Went && FolderFailed;
            _mailSendBtn.interactable = _letterStep == LetterStep.None || unsure;
            _mailSendBtn.GetComponentInChildren<Text>().text = unsure ? CheckSentLabel : SendLetterLabel;
        }

        // ---- The channels -------------------------------------------------------------------------------------

        private Button _chanSendBtn, _chanJoinBtn;
        private readonly TacSimSentLine _sentChannelLine = new TacSimSentLine(), _sentJoin = new TacSimSentLine();
        private string _lineOnChannel = string.Empty, _joinsAs = string.Empty;

        internal InputField ChannelBoxForTests => _chanSpeakInput;
        internal (InputField Alias, InputField Name) JoinBoxesForTests => (_chanJoinAliasInput, _chanJoinNameInput);

        private void SubmitChannelMessage()
        {
            if (string.IsNullOrWhiteSpace(_chanSpeakInput.text)) return;
            var channel = FindChannel(_selectedChannelName);
            if (channel == null || string.IsNullOrWhiteSpace(channel.Alias)) return;
            string typed = _chanSpeakInput.text, words = MushProtocol.StripControlChars(typed).Trim();
            if (words.Length == 0) return;
            string command = $"{channel.Alias} {words}";
            if (!_sentChannelLine.IsOut && MayGoAgain(_sentChannelLine, command) && Act(command))
            {
                _lineOnChannel = channel.Name;
                _sentChannelLine.Send(() =>
                {
                    // What the player has written behind it is the next line.
                    if (_chanSpeakInput.text.StartsWith(typed, StringComparison.Ordinal)) _chanSpeakInput.text = _chanSpeakInput.text.Substring(typed.Length);
                });
                ShowChannelButtons();
            }
            _chanSpeakInput.ActivateInputField();
        }

        private void SubmitJoinChannel()
        {
            if (_sentJoin.IsOut) return;
            string alias = _chanJoinAliasInput.text, name = _chanJoinNameInput.text;
            if (!MushProtocol.TryValidateSafeCommandToken(MushProtocol.StripControlChars(alias).Trim(), out string safeAlias) ||
                !MushProtocol.TryValidateSafeKeywordOrName(MushProtocol.StripControlChars(name).Trim(), out string safeName)) return;
            string command = $"addcom {safeAlias}={safeName}";
            if (!MayGoAgain(_sentJoin, command) || !Act(command)) return;
            _joinsAs = safeAlias;
            _sentJoin.Send(() =>
            {
                if (_chanJoinAliasInput.text == alias && _chanJoinNameInput.text == name) _chanJoinAliasInput.text = _chanJoinNameInput.text = string.Empty;
            });
            OnRefreshComsysRequested?.Invoke();
            ShowChannelButtons();
        }

        /// <summary>What got no answer may have gone out, so it takes a second press to send it once more.</summary>
        private bool MayGoAgain(TacSimSentLine sent, string command)
        {
            if (!sent.IsUnsure || _twice.Press(command)) return true;
            _answerPane.Say($"{LineUnsure} Press again to send them once more.");
            return false;
        }

        /// <summary>A line that the server says to the player's own command: a refusal, or that a line on an IC channel is on its way there.</summary>
        internal void Hear(in TacSimLogLine line)
        {
            bool refused = _sentChannelLine.Hear(line) | _sentJoin.Hear(line);
            // The words go over the relays there and come back later, or not at all. On every other channel they come back at once.
            if (!refused && _sentChannelLine.IsOut && line.Source == LogSource.System && line.Topic == "system" && FindChannel(_lineOnChannel) is { IsIc: true }) _sentChannelLine.Taken();
            ShowChannelButtons();
        }

        /// <summary>The server sends the words of the player to them too.</summary>
        private void HearOwnLine(MushChannelEvent said)
        {
            if (said.Actor?.Id == null || said.Actor.Id != _ws?.ActiveCharacter?.Id || !string.Equals(said.Channel.Trim(), _lineOnChannel, StringComparison.OrdinalIgnoreCase)) return;
            _sentChannelLine.Taken();
            ShowChannelButtons();
        }

        private void FollowJoin()
        {
            if (_channels.Exists(channel => string.Equals(channel.Alias, _joinsAs, StringComparison.OrdinalIgnoreCase))) _sentJoin.Taken();
            ShowChannelButtons();
        }

        private void FollowSentLines()
        {
            if (!(_sentChannelLine.RanOut() | _sentJoin.RanOut())) return;
            _answerPane.Say(LineUnsure);
            ShowChannelButtons();
        }

        private void ShowChannelButtons()
        {
            _chanSendBtn.interactable = !_sentChannelLine.IsOut;
            _chanJoinBtn.interactable = !_sentJoin.IsOut;
        }

        // ---- Another character --------------------------------------------------------------------------------

        private readonly TacSimWordsOfOneCharacter _words = new TacSimWordsOfOneCharacter();

        /// <summary>
        /// The words go together with what is known of their way, and as soon as another character plays. If the way were forgotten alone, a
        /// letter that may have gone out would stand there as a new one when the first character is back.
        /// </summary>
        private void KeepWordsOfOneCharacter()
        {
            if (_modalRoot == null || !_words.Follow(_ws?.ActiveCharacter?.Id, _modalRoot)) return;
            ForgetLetter();
            _sentChannelLine.Forget();
            _sentJoin.Forget();
            ShowChannelButtons();
        }
    }
}
