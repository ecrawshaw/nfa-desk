import SwiftUI

struct PresetSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var catalog: PresetCatalog?
    @State private var presetID = ""
    @State private var counts: [String: Int] = [:]
    @State private var calibers: [String: String] = [:]
    @State private var serial = ""
    @State private var mode = "keep"
    @State private var preview: PresetPreview?
    @State private var previewKey: String?
    @State private var error: String?
    @State private var saving = false
    @State private var added: [String] = []
    @State private var fileNow = false
    @State private var hasInteracted = false

    private var preset: SubmissionPreset? { catalog?.presets.first { $0.id == presetID } }
    private var key: String {
        ([presetID, serial, mode] + (preset?.variants ?? []).map { "\($0.id):\(counts[$0.id] ?? 0):\(calibers[$0.id] ?? "")" }).joined(separator: "|")
    }
    private var params: [String: Any] {
        ["preset": presetID, "serial": serial, "model_mode": mode,
         "picks": (preset?.variants ?? []).map { ["variant": $0.id, "count": counts[$0.id] ?? 0,
                                                "caliber": calibers[$0.id] ?? $0.calibers.first?.value ?? ""] as [String: Any] }]
    }
    private var canAdd: Bool {
        !saving && previewKey == key && error == nil && preview?.problems.isEmpty == true && preview?.rows.isEmpty == false
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(alignment: .top) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("ADD ITEMS").font(.caption.weight(.semibold)).tracking(1.4).foregroundStyle(.secondary)
                    Text("Add from a preset").font(.title.bold())
                    Text("One pack. A consistent starting point for every item.").foregroundStyle(.secondary)
                }
                Spacer()
                Button { dismiss() } label: { Image(systemName: "xmark") }
                    .buttonStyle(.plain).foregroundStyle(.secondary)
                    .accessibilityLabel("Close").disabled(saving)
            }
            Divider()
            if !added.isEmpty {
                Label("Added \(added.count) items to the queue", systemImage: "checkmark.circle.fill").foregroundStyle(.green)
                Text(added.joined(separator: ", ")).textSelection(.enabled)
                Spacer()
                HStack {
                    Spacer()
                    Button("Close") { dismiss() }
                    Button("File these now") { fileNow = true }.buttonStyle(.borderedProminent)
                }
            } else {
                Picker("Add items", selection: Binding(
                    get: { "preset" },
                    set: { destination in
                        guard destination != "preset", !saving else { return }
                        dismiss()
                        DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) {
                            if destination == "single" { model.showAdd = true }
                            else { model.showNfaAdd = true }
                        }
                    }
                )) {
                    Text("Single item").tag("single")
                    Text("From preset").tag("preset")
                    Text("SBR / SBS / AOW").tag("nfa")
                }.pickerStyle(.segmented).labelsHidden().fixedSize().disabled(saving)
                editor.disabled(saving)
                if let error { Text(error).foregroundStyle(.red) }
                HStack {
                    Spacer()
                    Button("Cancel") { dismiss() }.disabled(saving)
                    Button(saving ? "Adding…" : "Add \(preview?.rows.count ?? 0) items") { Task { await add() } }
                        .buttonStyle(.borderedProminent).disabled(!canAdd)
                }
            }
        }
        .padding(24).frame(width: 820, height: 760)
        .interactiveDismissDisabled(saving)
        .sheet(isPresented: $fileNow, onDismiss: { dismiss() }) {
            FilingWizard(preselected: added).environmentObject(model)
        }
        .task {
            do {
                catalog = try await model.engine("presets", as: PresetCatalog.self)
                let defaults = try await model.engine("add_defaults", as: AddDefaults.self)
                serial = defaults.serial
                presetID = catalog?.presets.first(where: { $0.id == model.presetPreselect })?.id ?? catalog?.presets.first?.id ?? ""
                resetPicks()
            } catch { self.error = error.localizedDescription }
        }
        .onDisappear { model.presetPreselect = nil }
        .onChange(of: presetID) { _, _ in resetPicks() }
        .task(id: key) { await updatePreview() }
    }

    private var editor: some View {
        VStack(alignment: .leading, spacing: 14) {
            ForEach(catalog?.problems ?? [], id: \.self) { problem in
                Label(problem, systemImage: "exclamationmark.triangle").font(.caption).foregroundStyle(.orange)
            }
            if catalog?.presets.isEmpty == true { Text("No presets found in presets/ or data/presets/.").foregroundStyle(.secondary) }
            HStack(alignment: .top, spacing: 20) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Design pack").font(.caption.weight(.medium))
                    Picker("Design pack", selection: Binding(get: { presetID }, set: { hasInteracted = true; presetID = $0 })) {
                        ForEach(catalog?.presets ?? []) { Text("\($0.name) · \($0.variants.count) variants").tag($0.id) }
                    }.labelsHidden()
                }.frame(maxWidth: .infinity, alignment: .leading)
                VStack(alignment: .leading, spacing: 6) {
                    Text("First serial number").font(.caption.weight(.medium))
                    TextField("First serial number", text: Binding(get: { serial }, set: { hasInteracted = true; serial = $0 })).textFieldStyle(DeskTextFieldStyle())
                }.frame(width: 250)
            }
            VStack(spacing: 0) {
                HStack {
                    Text("Variant").frame(maxWidth: .infinity, alignment: .leading)
                    Text("Caliber").frame(width: 160, alignment: .leading)
                    Text("OAL").frame(width: 70, alignment: .leading)
                    Text("Count").frame(width: 100, alignment: .leading)
                }.font(.caption).foregroundStyle(.secondary).padding(.leading, 42).padding(10)
                Divider()
                ScrollView {
                    VStack(spacing: 0) {
                        ForEach(preset?.variants ?? []) { variant in
                            variantRow(variant)
                            Divider()
                        }
                    }
                }.frame(height: 220)
            }.background(.background, in: RoundedRectangle(cornerRadius: 8))
                .overlay(RoundedRectangle(cornerRadius: 8).stroke(.separator))
            Picker("Model names", selection: Binding(get: { mode }, set: { hasInteracted = true; mode = $0 })) {
                Text("Keep model names").tag("keep")
                Text("Use “N/A”").tag("na")
            }.pickerStyle(.radioGroup).horizontalRadioGroupLayout()
            HStack {
                Text("INVENTORY PREVIEW").tracking(1)
                Text("· \(preview?.rows.count ?? 0) items").monospacedDigit()
                if previewKey != key && error == nil && !presetID.isEmpty { ProgressView().controlSize(.small) }
            }.font(.caption.weight(.semibold)).foregroundStyle(.secondary)
            ForEach(preview?.problems ?? [], id: \.self) { problem in
                Text(problem).font(.callout)
                    .foregroundStyle(!hasInteracted && problem.hasPrefix("Pick at least one model and how many")
                                     ? Color.secondary : Color.red)
            }
            Table(preview?.rows ?? []) {
                TableColumn("Serial", value: \.serial_number)
                TableColumn("Caliber", value: \.caliber)
                TableColumn("Length (in)", value: \.overall_length)
                TableColumn("Model", value: \.model)
                TableColumn("Status") { _ in Text("Queued").foregroundStyle(.secondary) }
            }.frame(minHeight: 100)
            Text("Serial numbers increment automatically.").font(.caption).foregroundStyle(.secondary)
        }
    }

    private func variantRow(_ variant: SubmissionPreset.Variant) -> some View {
        HStack(spacing: 12) {
            Toggle("Include \(variant.label)", isOn: Binding(
                get: { (counts[variant.id] ?? 0) > 0 },
                set: { hasInteracted = true; counts[variant.id] = $0 ? max(1, counts[variant.id] ?? 0) : 0 }
            )).labelsHidden().toggleStyle(.checkbox)
            VStack(alignment: .leading, spacing: 3) {
                Text(variant.label).fontWeight(.medium)
                Text(variant.model).font(.caption).foregroundStyle(.secondary)
            }.frame(maxWidth: .infinity, alignment: .leading)
            Picker("Caliber for \(variant.label)", selection: Binding(
                get: { calibers[variant.id] ?? variant.calibers.first?.value ?? "" },
                set: { hasInteracted = true; calibers[variant.id] = $0 }
            )) {
                ForEach(variant.calibers, id: \.value) { Text($0.label).tag($0.value) }
            }.labelsHidden().frame(width: 160)
            Text("\(variant.overall_length)″").frame(width: 70, alignment: .leading)
            Stepper(value: Binding(
                get: { max(1, counts[variant.id] ?? 0) },
                set: { hasInteracted = true; counts[variant.id] = $0 }
            ), in: 1...100) {
                Text("\(max(1, counts[variant.id] ?? 0))").monospacedDigit()
            }.frame(width: 100).disabled((counts[variant.id] ?? 0) == 0)
        }.padding(10)
    }

    private func resetPicks() {
        counts = [:]
        calibers = Dictionary(uniqueKeysWithValues: (preset?.variants ?? []).map { ($0.id, $0.calibers.first?.value ?? "") })
    }

    private func updatePreview() async {
        previewKey = nil
        guard !presetID.isEmpty, added.isEmpty else { return }
        let requestedKey = key
        let request = params
        do {
            try await Task.sleep(for: .milliseconds(300))
            let value = try await model.engine("preset_preview", request, as: PresetPreview.self)
            guard !Task.isCancelled, key == requestedKey else { return }
            preview = value
            previewKey = requestedKey
            error = nil
        } catch {
            if !Task.isCancelled { self.error = error.localizedDescription }
        }
    }

    private func add() async {
        guard canAdd else { return }
        saving = true
        do {
            let result = try await model.engine("preset_add", params, as: PresetAdded.self)
            added = result.added
            model.didWrite("Added \(added.count) items from a preset")
        } catch { self.error = error.localizedDescription }
        saving = false
    }
}
