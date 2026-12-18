import AppKit
import SwiftUI
import UniformTypeIdentifiers

private let accent = Color(red: 0.36, green: 0.32, blue: 0.79)

/// The helper's output (top) and its current question as native controls (bottom).
struct GuiSessionView: View {
    @ObservedObject var session: GuiSession
    @State private var showTranscript = false

    private var filing: FilingState? {
        guard let f = session.filing, !f.groups.isEmpty || f.yourTurn else { return nil }
        return f
    }

    var body: some View {
        VStack(spacing: 0) {
            if let filing {
                // While filing, the native panel is the view; the text transcript is one click away.
                FilingPanel(state: filing)
                    .frame(minHeight: 0, maxHeight: .infinity)
                    .layoutPriority(-1)
                    .background(Color(nsColor: .windowBackgroundColor))
                Divider()
                HStack {
                    Button(showTranscript ? "Hide transcript" : "Show transcript") { showTranscript.toggle() }
                        .buttonStyle(.plain).foregroundStyle(accent).font(.caption)
                    Spacer()
                }.padding(.horizontal, 16).padding(.vertical, 6)
                if showTranscript { log.frame(height: 180) }
            } else {
                log.frame(minHeight: 0, maxHeight: .infinity)
                    .layoutPriority(-1)  // the log takes what the question card leaves; it never pushes the card off screen
            }
            if let status = session.status {
                HStack(spacing: 8) {
                    ProgressView().controlSize(.small)
                    Text(status).font(.callout).foregroundStyle(.secondary)
                    Spacer()
                }.padding(.horizontal, 16).padding(.vertical, 8).background(.quaternary.opacity(0.35))
            }
            if let prompt = session.prompt {
                Divider()
                PromptCard(prompt: prompt, session: session).id(prompt.id)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private var log: some View {
        ScrollViewReader { proxy in
            ScrollView([.vertical, .horizontal]) {
                LazyVStack(alignment: .leading, spacing: 0) {
                    ForEach(session.lines) { line in
                        Text(line.text.characters.isEmpty ? AttributedString(" ") : line.text)
                            .font(.system(size: 12, design: .monospaced))
                            .lineLimit(1).fixedSize(horizontal: true, vertical: false)
                            .textSelection(.enabled)
                    }
                    Color.clear.frame(height: 1).id("bottom")
                }.padding(16).frame(maxWidth: .infinity, alignment: .leading)
            }
            .onChange(of: session.lines.count) { _, _ in proxy.scrollTo("bottom", anchor: .bottom) }
            .onChange(of: session.prompt?.id) { _, _ in proxy.scrollTo("bottom", anchor: .bottom) }
            .onAppear { proxy.scrollTo("bottom", anchor: .bottom) }
        }
        .background(Color(nsColor: .textBackgroundColor))
    }
}

struct PromptCard: View {
    let prompt: BridgePrompt
    @ObservedObject var session: GuiSession

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(alignment: .firstTextBaseline) {
                Image(systemName: icon).foregroundStyle(accent)
                Text(prompt.message.isEmpty ? "Continue" : prompt.message)
                    .font(.headline).fixedSize(horizontal: false, vertical: true).textSelection(.enabled)
                Spacer()
                if prompt.kind != .pause {
                    Button("Cancel") { session.cancel() }
                        .keyboardShortcut(.cancelAction).controlSize(.small)
                        .help("Same as Ctrl-C at this question (Esc)")
                }
            }
            if let error = prompt.error {
                Label(error, systemImage: "exclamationmark.circle.fill").foregroundStyle(.red).font(.callout)
            }
            switch prompt.kind {
            case .select: SelectPrompt(prompt: prompt, session: session)
            case .checkbox: CheckboxPrompt(prompt: prompt, session: session)
            case .confirm: ConfirmPrompt(prompt: prompt, session: session)
            case .pause:
                HStack {
                    Spacer()
                    Button("Continue") { if prompt.armed { session.answer("") } }
                        .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
                }
            case .text, .input, .path, .autocomplete: TextPrompt(prompt: prompt, session: session)
            }
        }
        .padding(18)
        .background(accent.opacity(0.05))
    }

    var icon: String {
        switch prompt.kind {
        case .select: "list.bullet"
        case .checkbox: "checklist"
        case .confirm: "questionmark.circle"
        case .path: "doc"
        case .pause: "return"
        default: "character.cursor.ibeam"
        }
    }
}

struct SelectPrompt: View {
    let prompt: BridgePrompt
    @ObservedObject var session: GuiSession
    @State private var highlight = 0
    @FocusState private var focused: Bool

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView {
                VStack(spacing: 3) {
                    ForEach(Array(prompt.choices.enumerated()), id: \.offset) { index, choice in
                        Button { choose(index) } label: {
                            HStack(spacing: 10) {
                                Text(index < 9 ? "\(index + 1)" : " ")
                                    .font(.system(size: 11, weight: .semibold, design: .rounded)).foregroundStyle(.secondary)
                                    .frame(width: 16)
                                Text(choice.title).foregroundStyle(choice.disabled == nil ? .primary : .secondary)
                                Spacer()
                                if let reason = choice.disabled, !reason.trimmingCharacters(in: .whitespaces).isEmpty {
                                    Text(reason).font(.caption).foregroundStyle(.tertiary)
                                }
                                if index == highlight && choice.disabled == nil {
                                    Image(systemName: "return").font(.caption).foregroundStyle(.secondary)
                                }
                            }
                            .padding(.horizontal, 12).padding(.vertical, 8)
                            .background(index == highlight ? accent.opacity(0.14) : Color.clear, in: RoundedRectangle(cornerRadius: 8))
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain).disabled(choice.disabled != nil).id(index)
                        .onHover { if $0 && choice.disabled == nil { highlight = index } }
                    }
                }
            }
            .frame(maxHeight: min(CGFloat(prompt.choices.count) * 38 + 8, 440))
            .onChange(of: highlight) { _, value in proxy.scrollTo(value) }
        }
        .focusable().focused($focused).focusEffectDisabled()
        .onKeyPress(.upArrow) { move(-1); return .handled }
        .onKeyPress(.downArrow) { move(1); return .handled }
        .onKeyPress(.return) { choose(highlight); return .handled }
        .onKeyPress(characters: .decimalDigits) { press in
            if let n = Int(press.characters), n >= 1, n <= min(9, prompt.choices.count) { choose(n - 1) }
            return .handled
        }
        .onAppear {
            highlight = prompt.defaultIndex ?? prompt.choices.firstIndex { $0.disabled == nil } ?? 0
            focused = true
        }
    }

    private func move(_ step: Int) {
        guard !prompt.choices.isEmpty else { return }
        var next = highlight
        for _ in prompt.choices.indices {
            next = (next + step + prompt.choices.count) % prompt.choices.count
            if prompt.choices[next].disabled == nil { highlight = next; return }
        }
    }

    private func choose(_ index: Int) {
        guard prompt.armed, prompt.choices.indices.contains(index), prompt.choices[index].disabled == nil else { return }
        session.answer(index)
    }
}

struct CheckboxPrompt: View {
    let prompt: BridgePrompt
    @ObservedObject var session: GuiSession
    @State private var ticked: Set<Int> = []

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Button("Select all") { ticked = Set(prompt.choices.indices.filter { prompt.choices[$0].disabled == nil }) }
                Button("Select none") { ticked = [] }
                Spacer()
                Text("\(ticked.count) selected").font(.caption).foregroundStyle(.secondary)
            }.controlSize(.small)
            ScrollView {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(Array(prompt.choices.enumerated()), id: \.offset) { index, choice in
                        Toggle(isOn: Binding(get: { ticked.contains(index) },
                                             set: { if $0 { ticked.insert(index) } else { ticked.remove(index) } })) {
                            HStack {
                                Text(choice.title)
                                if let reason = choice.disabled { Text(reason).font(.caption).foregroundStyle(.tertiary) }
                            }
                        }
                        .toggleStyle(.checkbox).disabled(choice.disabled != nil)
                    }
                }.frame(maxWidth: .infinity, alignment: .leading)
            }.frame(maxHeight: min(CGFloat(prompt.choices.count) * 26 + 8, 300))
            HStack {
                Spacer()
                Button("Continue") { if prompt.armed { session.answer(ticked.sorted()) } }
                    .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
            }
        }
        .onAppear { ticked = Set(prompt.choices.indices.filter { prompt.choices[$0].checked }) }
    }
}

struct ConfirmPrompt: View {
    let prompt: BridgePrompt
    @ObservedObject var session: GuiSession

    var body: some View {
        HStack(spacing: 10) {
            if prompt.deliberate {
                Label("Choose deliberately: this opens the browser or files again.", systemImage: "hand.raised")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            button("No", value: false)
            button("Yes", value: true)
        }
    }

    @ViewBuilder
    private func button(_ title: String, value: Bool) -> some View {
        let isDefault = !prompt.deliberate && prompt.defaultBool == value
        let b = Button(title) { if prompt.armed { session.answer(value) } }.frame(minWidth: 70)
        if isDefault {
            b.keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
        } else {
            b.buttonStyle(.bordered)
        }
    }
}

struct TextPrompt: View {
    let prompt: BridgePrompt
    @ObservedObject var session: GuiSession
    @State private var text = ""
    @State private var dropping = false
    @FocusState private var focused: Bool

    var suggestions: [String] {
        guard prompt.kind == .autocomplete else { return [] }
        let all = prompt.choices.map(\.title)
        let q = text.trimmingCharacters(in: .whitespaces)
        if q.isEmpty { return [] }
        let hits = all.filter { $0.localizedCaseInsensitiveContains(q) }
        return hits.count == 1 && hits[0].caseInsensitiveCompare(q) == .orderedSame ? [] : Array(hits.prefix(8))
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Group {
                    if prompt.secret {
                        SecureField("", text: $text)
                    } else {
                        TextField(placeholder, text: $text)
                    }
                }
                .textFieldStyle(DeskTextFieldStyle()).font(prompt.kind == .path ? .system(.body, design: .monospaced) : .body)
                .focused($focused).onSubmit(submit)
                if prompt.kind == .path {
                    Button("Choose…", action: choose)
                }
                Button(prompt.kind == .input && text.isEmpty ? "Continue" : "OK", action: submit)
                    .keyboardShortcut(.defaultAction).buttonStyle(.borderedProminent)
            }
            if !suggestions.isEmpty {
                ScrollView(.horizontal) {
                    HStack {
                        ForEach(suggestions, id: \.self) { s in
                            Button(s) { text = s }.controlSize(.small)
                        }
                    }
                }
            }
            if prompt.kind == .path {
                Text(prompt.directories ? "Drop a folder here, or choose one." : "Drop a file here, or choose one.")
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .padding(dropping ? 6 : 0)
        .overlay(RoundedRectangle(cornerRadius: 8).stroke(accent, lineWidth: dropping ? 2 : 0))
        .onDrop(of: [.fileURL], isTargeted: $dropping) { providers in
            guard prompt.kind == .path || prompt.kind == .text, let provider = providers.first else { return false }
            _ = provider.loadObject(ofClass: URL.self) { url, _ in
                if let url { DispatchQueue.main.async { text = url.path } }
            }
            return true
        }
        .onAppear { text = prompt.defaultText; focused = true }
    }

    var placeholder: String {
        switch prompt.kind {
        case .path: prompt.directories ? "Folder path" : "File path"
        case .input: "Type an answer, or leave it empty and continue"
        default: ""
        }
    }

    private func submit() {
        guard prompt.armed else { return }
        session.answer(text)
    }

    private func choose() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = !prompt.directories
        panel.canChooseDirectories = prompt.directories
        panel.allowsMultipleSelection = false
        panel.message = prompt.message
        if !text.isEmpty { panel.directoryURL = URL(fileURLWithPath: text).deletingLastPathComponent() }
        if panel.runModal() == .OK, let url = panel.url { text = url.path }
    }
}
