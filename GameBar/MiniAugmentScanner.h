// The mini wave widget's augment row: one button asks the main program to read the screen, the other sends the
// previewed augments. With the augment choice on screen the row shows its cards (usually three), for the own champion;
// without it, the augments chat named (teammates' own, and enemies' a teammate pointed at), kept for the game, one
// champion at a time (tap the text for the next; enemies are marked 对面). The preview shows only names; the main
// program adds arammeta's win and pick rates when it builds the chat message, the same message the detail page's
// augment send produces. Nothing is sent without the send button.
#pragma once
#include "VoiceProtocol.h"

struct MiniAugmentScanner : std::enable_shared_from_this<MiniAugmentScanner>
{
    enum class State
    {
        Idle,
        Scanning,
        Recognized,
        Sending,
        Cancelling,
    };
    struct Card
    {
        int id;
        hstring name;
    };
    // A teammate whose augments chat named: the slot and champion the chat request names, and the augments in the
    // order they were first read.
    struct Teammate
    {
        int slot;
        int champion;
        hstring name;
        std::vector<Card> cards;
        // Augment ids already delivered for this champion this game; a later send names only the others. Kept in
        // memory only and dropped with the game.
        std::vector<int> sent;
    };
    // The main program accepts this many augments in one request.
    static constexpr size_t MaxSentAugments = 8;
    // A choice offers two to four cards, as the main program reads them.
    static constexpr size_t MinCards = 2, MaxCards = 4;
    // Snapshot slots from here on are the other team; chat lines that point at an enemy credit its augment there.
    static constexpr int EnemyFirstSlot = 5;
    // A scan reads one frame and a few strips; the full-frame fallback stays well under this.
    static constexpr int64_t ScanTimeoutMilliseconds = 15000;

    Grid row;
    Button scan, send;
    TextBlock text = MakeText(L"", 12, 0xe2eef3);
    XboxGameBarWidget widget{nullptr};
    // While a scan runs the answer is read every 200 ms; the view's 500 ms tick covers sending.
    DispatcherTimer scanPoll;
    bool scanPollBound = false;
    State state = State::Idle;
    // The choice last read on screen, for the own champion.
    std::vector<Card> cards;
    // Teammates' augments read from chat this game; the row shows one of them while showingChat.
    std::vector<Teammate> teammates;
    size_t shownTeammate = 0;
    bool showingChat = false;
    // What a queued send names, fixed when it is queued so switching champion meanwhile does not change it.
    int sendSlot = -1, sendChampion = 0;
    std::vector<int> sendIds;
    bool sendFromChat = false;
    // The choice on screen was delivered once; the send button then reads 重发.
    bool offerSent = false;
    // brief is the one or two words the row shows; hint keeps the full reason for the tooltip.
    hstring brief, hint, session;
    hstring scanId, scanSession, chatId, chatSession;
    int64_t scanCreated = 0, chatCreated = 0;
    // The own player's slot and champion in the snapshot, which the augment chat request names.
    int selfSlot = -1, selfChampion = 0;
    bool available = false, stopped = false, chatDismissed = false, scanReading = false, chatReading = false;
    bool sendFailed = false, chatWriting = false, scanCleanup = false, chatCleanup = false;
    // Set while the voice row has a chat request out; the two rows share the one chat request file.
    bool chatBlocked = false;
    hstring pendingChatWrite;

    MiniAugmentScanner()
    {
        ColumnDefinition scanColumn, textColumn, sendColumn;
        scanColumn.Width({1, GridUnitType::Auto});
        sendColumn.Width({1, GridUnitType::Auto});
        for (auto const &column : {scanColumn, textColumn, sendColumn})
            row.ColumnDefinitions().Append(column);
        row.Margin({0, 4, 0, 0});
        scan.Padding({8, 3, 8, 3});
        scan.BorderThickness({0});
        scan.Click([this](auto &&, auto &&) { OnScan(); });
        row.Children().Append(scan);
        text.VerticalAlignment(VerticalAlignment::Center);
        text.TextTrimming(TextTrimming::CharacterEllipsis);
        text.Margin({8, 0, 8, 0});
        text.Tapped([this](auto &&, auto &&) { NextTeammate(); });
        Grid::SetColumn(text, 1);
        row.Children().Append(text);
        send.Padding({12, 3, 12, 3});
        send.BorderThickness({0});
        send.Click([this](auto &&, auto &&) { OnSend(); });
        Grid::SetColumn(send, 2);
        row.Children().Append(send);
        Refresh();
    }
    bool Sending() const
    {
        return state == State::Sending || state == State::Cancelling;
    }
    // Called with every snapshot: losing the connection or changing game drops a scan or send in progress.
    void Update(bool value, hstring const &nextSession, int slot, int champion)
    {
        bool changed = session != nextSession;
        available = value;
        session = nextSession;
        selfSlot = slot;
        selfChampion = champion;
        if (changed)
        {
            teammates.clear();
            showingChat = false;
        }
        if ((!available || changed) && state != State::Idle)
        {
            Cancel();
            SetHint(L"", L"");
        }
        Refresh();
    }
    void Tick()
    {
        if (stopped)
            return;
        if (state == State::Scanning)
            ReadScanStatus();
        else if (Sending())
            ReadChatStatus();
    }
    // Leaving Game Bar is the main program's signal to type into the game.
    void DisplayModeChanged()
    {
        if (state == State::Sending)
            SaveChatRequest();
    }
    void Stop()
    {
        if (state != State::Idle)
            Cancel();
        stopped = true;
        scanPoll.Stop();
    }
    void Preview(std::vector<Card> const &value)
    {
        cards = value;
        state = State::Recognized;
        available = true;
        Refresh();
    }

    void OnScan()
    {
        if (!available || scanCleanup || chatCleanup || !widget || (state != State::Idle && state != State::Recognized))
            return;
        scanId = NewRequestId();
        scanSession = session;
        scanCreated = Now();
        cards.clear();
        offerSent = false;
        sendFailed = false;
        SetHint(L"", L"");
        state = State::Scanning;
        WriteScanRequest();
        StartScanPoll();
        Trace(L"wave-mini-augment-scan");
        Refresh();
    }
    void OnSend()
    {
        if (state == State::Sending)
        {
            state = State::Cancelling;
            SaveChatRequest();
            Trace(L"wave-mini-augment-send-cancel");
        }
        else if (CanSend())
            QueueSend();
        Refresh();
    }
    bool CanSend() const
    {
        if (!available || state != State::Recognized || chatCleanup || chatBlocked)
            return false;
        return showingChat ? !Shown().empty() : !cards.empty() && selfSlot >= 0 && selfChampion > 0;
    }
    // Nothing new to send: the button sends everything shown again. 「已发送」 only means the keys were typed into
    // the game; a message the game dropped (chat already open, focus elsewhere) must still be sendable.
    bool Resend() const
    {
        return showingChat ? Unsent().empty() && !Shown().empty() : offerSent;
    }
    // What a send would name: the choice on screen, or the shown teammate's augments not delivered yet.
    std::vector<Card> Unsent() const
    {
        if (!showingChat || shownTeammate >= teammates.size())
            return Shown();
        auto const &teammate = teammates[shownTeammate];
        std::vector<Card> unsent;
        for (auto const &card : teammate.cards)
            if (std::find(teammate.sent.begin(), teammate.sent.end(), card.id) == teammate.sent.end())
                unsent.push_back(card);
        return unsent;
    }
    // The augments the row shows: the shown teammate's, or the choice on screen.
    std::vector<Card> const &Shown() const
    {
        static std::vector<Card> const none;
        if (!showingChat)
            return cards;
        return shownTeammate < teammates.size() ? teammates[shownTeammate].cards : none;
    }
    // Tapping the text shows the next teammate whose augments chat named, also after a send cleared the row.
    void NextTeammate()
    {
        if (teammates.empty() || !available || (state != State::Idle && state != State::Recognized))
            return;
        shownTeammate = showingChat ? (shownTeammate + 1) % teammates.size() : 0;
        showingChat = true;
        state = State::Recognized;
        sendFailed = false;
        SetHint(L"", L"");
        Refresh();
    }
    void StartScanPoll()
    {
        if (!scanPollBound)
        {
            scanPollBound = true;
            scanPoll.Interval(std::chrono::milliseconds(200));
            scanPoll.Tick(
                [weak = weak_from_this()](auto &&, auto &&)
                {
                    auto self = weak.lock();
                    if (!self || self->stopped || self->state != State::Scanning)
                    {
                        if (self)
                            self->scanPoll.Stop();
                        return;
                    }
                    self->ReadScanStatus();
                });
        }
        scanPoll.Start();
    }
    fire_and_forget WriteScanRequest()
    {
        auto lifetime = shared_from_this();
        auto id = scanId;
        JsonObject request;
        request.Insert(L"protocol", JsonValue::CreateNumberValue(1));
        request.Insert(L"id", JsonValue::CreateStringValue(scanId));
        request.Insert(L"session", JsonValue::CreateStringValue(scanSession));
        request.Insert(L"createdAt", JsonValue::CreateNumberValue(double(scanCreated)));
        try
        {
            co_await WriteBridgeFileAsync(
                L"augment-scan-request.tmp", L"augment-scan-request.json", request.Stringify());
        }
        catch (hresult_error const &e)
        {
            if (!stopped && id == scanId && state == State::Scanning)
            {
                state = cards.empty() ? State::Idle : State::Recognized;
                SetHint(L"请重试", L"识别请求未能写入，请重试。");
                Refresh();
            }
            Trace(L"wave-mini-augment-write-error " + e.message());
        }
    }
    fire_and_forget ReadScanStatus()
    {
        if (scanReading || scanCleanup)
            co_return;
        auto lifetime = shared_from_this();
        auto id = scanId;
        scanReading = true;
        try
        {
            auto data = co_await ReadBridgeFileAsync(L"augment-scan-status.json", 8192);
            if (!stopped && id == scanId && state == State::Scanning)
                ApplyScanStatus(data);
        }
        catch (...)
        {
            // The main process replaces the status atomically; a missing or partial reply is retried next tick.
        }
        if (!stopped && id == scanId && state == State::Scanning && Now() - scanCreated > ScanTimeoutMilliseconds)
        {
            state = State::Idle;
            SetHint(L"超时", L"识别没有响应，请确认 League 正在运行后重新识别。");
            ForgetScan();
            Trace(L"wave-mini-augment-timeout");
        }
        scanReading = false;
        if (!stopped)
            Refresh();
    }
    // Only a complete answer for this request counts. A choice of two to four cards is kept whole, as the main program
    // sends it only when every card was read; chat picks join the game's teammates, and the row shows the first
    // teammate this answer named.
    void ApplyScanStatus(JsonObject const &data)
    {
        if (data.GetNamedNumber(L"protocol", 0) != 1 || data.GetNamedString(L"id", L"") != scanId ||
            data.GetNamedString(L"session", L"") != scanSession || !data.GetNamedBoolean(L"complete", false))
            return;
        bool done = data.GetNamedString(L"state", L"") == L"done";
        auto kind = data.GetNamedString(L"kind", L"");
        bool found = false;
        if (done && kind == L"offer")
        {
            auto read = ReadCards(data.GetNamedArray(L"cards", JsonArray()));
            found = read.size() >= MinCards && read.size() <= MaxCards;
            cards = found ? read : std::vector<Card>();
            showingChat = false;
        }
        else if (done && kind == L"chat")
            found = MergeTeammates(data.GetNamedArray(L"picks", JsonArray()));
        state = found ? State::Recognized : State::Idle;
        SetHint(found ? L"" : L"未识别", found ? L"" : data.GetNamedString(L"message", L""));
        ForgetScan();
        Trace(found ? L"wave-mini-augment-recognized kind=" + kind : L"wave-mini-augment-unrecognized");
    }
    static std::vector<Card> ReadCards(JsonArray const &values)
    {
        std::vector<Card> read;
        for (auto const &value : values)
        {
            if (value.ValueType() != JsonValueType::Object)
                continue;
            auto card = value.GetObject();
            int id = static_cast<int>(card.GetNamedNumber(L"id", 0));
            auto name = card.GetNamedString(L"name", L"");
            if (id > 0 && !name.empty())
                read.push_back({id, name});
        }
        return read;
    }
    // A slot that now holds another champion starts over; an augment already known is not repeated.
    bool MergeTeammates(JsonArray const &picks)
    {
        bool first = true;
        for (auto const &value : picks)
        {
            if (value.ValueType() != JsonValueType::Object)
                continue;
            auto pick = value.GetObject();
            int slot = static_cast<int>(pick.GetNamedNumber(L"slot", -1));
            int champion = static_cast<int>(pick.GetNamedNumber(L"championId", 0));
            Card card{static_cast<int>(pick.GetNamedNumber(L"id", 0)), pick.GetNamedString(L"name", L"")};
            if (slot < 0 || champion <= 0 || card.id <= 0 || card.name.empty())
                continue;
            auto teammate = std::find_if(
                teammates.begin(), teammates.end(), [slot](Teammate const &known) { return known.slot == slot; });
            if (teammate == teammates.end())
                teammate = teammates.insert(teammates.end(), Teammate{slot, champion, L"", {}, {}});
            if (teammate->champion != champion)
                *teammate = Teammate{slot, champion, L"", {}, {}};
            teammate->name = pick.GetNamedString(L"champion", L"");
            if (std::none_of(teammate->cards.begin(),
                             teammate->cards.end(),
                             [&card](Card const &known) { return known.id == card.id; }))
                teammate->cards.push_back(card);
            if (first)
                shownTeammate = static_cast<size_t>(teammate - teammates.begin());
            first = false;
        }
        if (!first)
            showingChat = true;
        return !first;
    }
    // The request and answer belong to this widget only; both go once the answer is read or given up.
    fire_and_forget ForgetScan()
    {
        if (scanCleanup || scanId.empty())
            co_return;
        auto lifetime = shared_from_this();
        auto id = scanId;
        scanCleanup = true;
        co_await DeleteBridgeFileIfOwnedAsync(L"augment-scan-request.json", id, 1024);
        co_await DeleteBridgeFileIfOwnedAsync(L"augment-scan-status.json", id, 8192);
        if (scanId == id)
            scanId = L"";
        scanCleanup = false;
        if (!stopped)
            Refresh();
    }

    void QueueSend()
    {
        sendFromChat = showingChat && shownTeammate < teammates.size();
        sendSlot = sendFromChat ? teammates[shownTeammate].slot : selfSlot;
        sendChampion = sendFromChat ? teammates[shownTeammate].champion : selfChampion;
        sendIds.clear();
        for (auto const &card : Resend() ? Shown() : Unsent())
            if (sendIds.size() < MaxSentAugments)
                sendIds.push_back(card.id);
        chatId = NewRequestId();
        chatSession = session;
        chatCreated = Now();
        SetHint(L"回游戏发送", L"请在 20 秒内按 Win＋G 返回游戏，保持聊天输入框关闭。");
        sendFailed = false;
        state = State::Sending;
        SaveChatRequest();
        Trace(L"wave-mini-augment-send");
    }
    void Cancel()
    {
        if (state == State::Scanning)
            ForgetScan();
        else if (Sending())
        {
            state = State::Cancelling;
            SaveChatRequest();
            ForgetSend();
        }
        state = State::Idle;
        cards.clear();
        offerSent = false;
    }
    // The detail page's augment request, naming the champion shown when the send was queued and its augment ids;
    // the main program looks up their rates and checks the slot still holds that champion.
    void SaveChatRequest()
    {
        if (chatId.empty() || !widget)
            return;
        chatDismissed = widget.GameBarDisplayMode() == XboxGameBarDisplayMode::PinnedOnly;
        JsonArray ids;
        for (int id : sendIds)
            ids.Append(JsonValue::CreateNumberValue(id));
        JsonObject request;
        request.Insert(L"protocol", JsonValue::CreateNumberValue(1));
        request.Insert(L"id", JsonValue::CreateStringValue(chatId));
        request.Insert(L"session", JsonValue::CreateStringValue(chatSession));
        request.Insert(L"target", JsonValue::CreateStringValue(L"single"));
        request.Insert(L"kind", JsonValue::CreateStringValue(L"augments"));
        request.Insert(L"slot", JsonValue::CreateNumberValue(sendSlot));
        request.Insert(L"championId", JsonValue::CreateNumberValue(sendChampion));
        request.Insert(L"augments", ids);
        request.Insert(L"updatedAt", JsonValue::CreateNumberValue(double(chatCreated)));
        request.Insert(L"dismissed", JsonValue::CreateBooleanValue(chatDismissed));
        request.Insert(L"cancelled", JsonValue::CreateBooleanValue(state == State::Cancelling));
        pendingChatWrite = request.Stringify();
        WriteChatRequest();
    }
    fire_and_forget WriteChatRequest()
    {
        if (chatWriting)
            co_return;
        auto lifetime = shared_from_this();
        chatWriting = true;
        try
        {
            while (!pendingChatWrite.empty())
            {
                auto value = pendingChatWrite;
                pendingChatWrite = L"";
                co_await WriteBridgeFileAsync(L"chat-request.tmp", L"chat-request.json", value);
            }
        }
        catch (hresult_error const &e)
        {
            pendingChatWrite = L"";
            if (Sending())
            {
                state = State::Recognized;
                SetHint(L"请重试", L"发送请求未能写入，请重试。");
                sendFailed = true;
            }
            Trace(L"wave-mini-augment-send-write-error " + e.message());
        }
        chatWriting = false;
        if (!stopped)
            Refresh();
    }
    fire_and_forget ReadChatStatus()
    {
        if (chatReading || !widget)
            co_return;
        auto lifetime = shared_from_this();
        auto id = chatId;
        chatReading = true;
        if ((widget.GameBarDisplayMode() == XboxGameBarDisplayMode::PinnedOnly) != chatDismissed)
            SaveChatRequest();
        try
        {
            auto data = co_await ReadBridgeFileAsync(L"chat-status.json", 8192);
            if (!stopped && id == chatId && ChatStatusMatches(data, chatId, chatSession))
                ApplyChatStatus(data);
        }
        catch (...)
        {
            // An atomic bridge update may briefly remove the reply; keep polling until completion or timeout.
        }
        if (!stopped && id == chatId && Sending() && Now() - chatCreated > ChatTimeoutMilliseconds)
        {
            state = State::Recognized;
            SetHint(L"超时", L"发送请求已超时，请确认 League 正在运行后重试。");
            sendFailed = true;
            ForgetSend();
            Trace(L"wave-mini-augment-send-timeout");
        }
        chatReading = false;
        if (!stopped)
            Refresh();
    }
    // A delivered message clears the row; anything else keeps the augments so the player can send again.
    void ApplyChatStatus(JsonObject const &data)
    {
        auto message = data.GetNamedString(L"message", L"");
        auto result = data.GetNamedString(L"state", L"");
        if (!data.GetNamedBoolean(L"complete", false))
        {
            SetHint(result == L"waiting" ? L"回游戏发送" : L"发送中…", message);
            return;
        }
        SetHint(result == L"input-complete" ? L"已发送" : result == L"cancelled" ? L"已取消" : L"未发送", message);
        Trace(L"wave-mini-augment-send-complete state=" + result);
        // A delivered message keeps the row as it was, so the same augments can be sent again if the game dropped it.
        if (result == L"input-complete")
        {
            state = State::Recognized;
            offerSent = offerSent || !sendFromChat;
            MarkSent();
        }
        else
        {
            state = State::Recognized;
            sendFailed = true;
        }
        ForgetSend();
    }
    // Only a delivered message counts; the teammate must still hold the champion the message named.
    void MarkSent()
    {
        if (!sendFromChat)
            return;
        for (auto &teammate : teammates)
            if (teammate.slot == sendSlot && teammate.champion == sendChampion)
                teammate.sent.insert(teammate.sent.end(), sendIds.begin(), sendIds.end());
    }
    fire_and_forget ForgetSend()
    {
        if (chatCleanup || chatId.empty())
            co_return;
        auto lifetime = shared_from_this();
        apartment_context ui;
        auto id = chatId;
        chatCleanup = true;
        while (chatWriting)
        {
            co_await resume_after(std::chrono::milliseconds(100));
            co_await ui;
        }
        co_await DeleteBridgeFileIfOwnedAsync(L"chat-request.json", id, 4096);
        if (chatId == id)
            chatId = L"";
        chatCleanup = false;
        if (!stopped)
            Refresh();
    }

    void Refresh()
    {
        bool scanning = state == State::Scanning;
        bool shown = state == State::Recognized && !Shown().empty();
        hstring label = scanning ? L"识别中…" : shown ? L"重新识别" : L"识别海克斯";
        scan.Content(scanning ? SymbolIcon(Symbol::More) : SymbolIcon(shown ? Symbol::Refresh : Symbol::Camera));
        scan.Background(MakeBrush(0x143542));
        ToolTipService::SetToolTip(scan, box_value(label));
        Windows::UI::Xaml::Automation::AutomationProperties::SetName(scan, label);
        scan.IsEnabled(available && !scanCleanup && !chatCleanup &&
                       (state == State::Idle || state == State::Recognized));
        bool pending = Sending();
        send.Content(MakeText(pending ? L"取消" : Resend() ? L"重发" : L"发送", 12));
        send.Background(MakeBrush(pending ? 0x5a3a2a : 0x007f8f));
        send.IsEnabled(state == State::Sending || CanSend());
        RefreshText();
    }
    void SetHint(hstring const &shortText, hstring const &detail)
    {
        brief = shortText;
        hint = detail;
    }
    // The row shows the choice's cards, a teammate's augments not yet sent after the champion's name, or a word or two
    // of status; the tooltip has the full reason and how to switch teammate.
    void RefreshText()
    {
        bool chat = showingChat && shownTeammate < teammates.size();
        std::wstring names;
        for (auto const &card : Unsent())
            names += (names.empty() ? L"" : chat ? L"、" : L" · ") + std::wstring(card.name);
        if (chat)
        {
            size_t sent = Shown().size() - Unsent().size();
            names = std::wstring(teammates[shownTeammate].slot >= EnemyFirstSlot ? L"对面·" : L"") +
                    std::wstring(teammates[shownTeammate].name) + L"：" + (names.empty() ? L"已全部发送" : names) +
                    (sent > 0 ? L"（已发 " + std::to_wstring(sent) + L" 个）" : L"");
        }
        else if (offerSent && !names.empty())
            names += L"（已发送）";
        bool showNames = state == State::Recognized && !sendFailed && !names.empty();
        hstring value = state == State::Scanning ? hstring(L"识别中…")
                        : showNames              ? hstring(names + (chat && teammates.size() > 1 ? L" ▸" : L""))
                        : !brief.empty()         ? brief
                        : !teammates.empty()     ? hstring(L"点这里查看已识别的海克斯")
                        : state == State::Idle   ? hstring(L"三选一或聊天里展示海克斯时点击识别")
                                                 : hstring(names);
        text.Text(value);
        text.Foreground(MakeBrush(showNames ? 0xe2eef3 : state == State::Idle && brief.empty() ? 0x91acbb : 0xdbc47f));
        std::wstring tip = names.empty() ? L"" : L"识别结果：" + names + L"\n发送时附 arammeta 调整后胜率和选取率";
        if (Resend())
            tip += (tip.empty() ? L"" : L"\n") + std::wstring(L"游戏里没看到这条消息时，点「重发」再发一次");
        if (teammates.size() > 1 || (!showingChat && !teammates.empty()))
            tip += (tip.empty() ? L"" : L"\n") + std::wstring(L"点文字切换英雄");
        if (!hint.empty())
            tip += (tip.empty() ? L"" : L"\n") + std::wstring(hint);
        ToolTipService::SetToolTip(text, tip.empty() ? nullptr : box_value(hstring(tip)));
    }
};
