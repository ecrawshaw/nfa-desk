import SwiftUI

/// New preset, or edit one. Saved by the engine to data/presets/ (yours); saving a shared preset makes your own copy,
/// which replaces the shared one until you delete it.
struct PresetEditorSheet: View {
    struct Existing {
        let id: String
        let name: String
        let designer: String
        let source: String
        let origin: String
        let variants: [SubmissionPreset.Variant]
    }

    private struct DraftCaliber: Identifiable {
        let id = UUID()
        var value = ""
        var label = ""
    }

    private struct DraftModel: Identifiable {
        let id = UUID()
        var key = ""
        var label = ""
        var model = ""
        var length = ""
        var calibers = [DraftCaliber()]
    }

    private struct SaveResult: Decodable {
        let saved: Bool
        let id: String
        let problems: [String]
    }

    let existing: Existing?
    let onSaved: () -> Void

    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var designer = ""
    @State private var source = ""
    @State private var models = [DraftModel()]
    @State private var problems: [String] = []
    @State private var error: String?
    @State private var saving = false

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(alignment: .top) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("PRESETS").font(.caption.weight(.semibold)).tracking(1.4).foregroundStyle(.secondary)
                    Text(existing == nil ? "New preset" : "Edit \(existing!.name)").font(.title.bold())
                    Text("One design and its models, so a batch of Form 1s starts from the same lengths and calibers.")
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Button { dismiss() } label: { Image(systemName: "xmark") }
                    .buttonStyle(.plain).foregroundStyle(.secondary)
                    .accessibilityLabel("Close").disabled(saving)
            }
            if existing?.origin == "shared" {
                Label("This preset comes with NFA Desk. Saving makes your own copy, which replaces it until you delete your copy.",
                      systemImage: "info.circle").font(.callout).foregroundStyle(.secondary)
            }
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 10) {
                        GridRow {
                            Text("Name").gridColumnAlignment(.trailing)
                            TextField("", text: $name, prompt: Text("e.g. EX1"))
                        }
                        GridRow {
                            Text("Designer")
                            TextField("", text: $designer, prompt: Text("Optional"))
                        }
                        GridRow {
                            Text("Source")
                            TextField("", text: $source, prompt: Text("Optional: where the lengths come from, e.g. the build guide"))
                        }
                    }.textFieldStyle(.roundedBorder)

                    Text("MODELS").font(.caption.weight(.semibold)).tracking(1.4).foregroundStyle(.secondary)
                    ForEach($models) { $draft in
                        modelCard($draft)
                    }
                    Button("Add model", systemImage: "plus") { models.append(DraftModel()) }
                }.padding(.trailing, 8)
            }
            if !problems.isEmpty {
                VStack(alignment: .leading, spacing: 4) {
                    ForEach(problems, id: \.self) { Label($0, systemImage: "exclamationmark.triangle").foregroundStyle(.orange) }
                }
            }
            if let error { Text(error).foregroundStyle(.red) }
            HStack {
                Text("Saved to your data folder (data/presets/).").font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button("Cancel") { dismiss() }.disabled(saving)
                Button(saving ? "Saving…" : "Save preset") { Task { await save() } }
                    .buttonStyle(.borderedProminent).keyboardShortcut(.defaultAction)
                    .disabled(saving || name.trimmingCharacters(in: .whitespaces).isEmpty)
            }
        }
        .padding(24).frame(width: 760, height: 720)
        .interactiveDismissDisabled(saving)
        .disabled(saving)
        .onAppear(perform: fill)
    }

    private func modelCard(_ draft: Binding<DraftModel>) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                field("Label", "e.g. 9mm, 1/2x28 mount", draft.label)
                field("Model name on the forms", "e.g. EX1 9MM", draft.model)
                field("Overall length (in)", "e.g. 6.62", draft.length).frame(width: 140)
                Button { models.removeAll { $0.id == draft.wrappedValue.id } } label: { Image(systemName: "trash") }
                    .buttonStyle(.borderless).accessibilityLabel("Remove this model")
                    .disabled(models.count == 1).padding(.top, 18)
            }
            Text("Calibers (the first is the default)").font(.caption.weight(.medium))
            ForEach(draft.calibers) { $caliber in
                HStack(spacing: 10) {
                    TextField("", text: $caliber.value, prompt: Text("On the form, e.g. 9")).frame(width: 180)
                    TextField("", text: $caliber.label, prompt: Text("Shown in the picker, e.g. 9mm Luger"))
                    Button { draft.wrappedValue.calibers.removeAll { $0.id == caliber.id } } label: { Image(systemName: "minus.circle") }
                        .buttonStyle(.borderless).accessibilityLabel("Remove this caliber")
                        .disabled(draft.wrappedValue.calibers.count == 1)
                }
            }
            Button("Add caliber", systemImage: "plus") { draft.wrappedValue.calibers.append(DraftCaliber()) }
                .buttonStyle(.borderless).font(.callout)
        }
        .textFieldStyle(.roundedBorder)
        .padding(14).background(.background, in: RoundedRectangle(cornerRadius: 10))
        .overlay(RoundedRectangle(cornerRadius: 10).stroke(Color.primary.opacity(0.1)))
    }

    private func field(_ title: String, _ prompt: String, _ text: Binding<String>) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.caption.weight(.medium))
            TextField("", text: text, prompt: Text(prompt))
        }
    }

    private func fill() {
        guard let existing else { return }
        name = existing.name
        designer = existing.designer
        source = existing.source
        models = existing.variants.map { v in
            DraftModel(key: v.id, label: v.label, model: v.model, length: v.overall_length,
                       calibers: v.calibers.map { DraftCaliber(value: $0.value, label: $0.label) })
        }
        if models.isEmpty { models = [DraftModel()] }
    }

    private func save() async {
        saving = true
        error = nil
        defer { saving = false }
        let preset: [String: Any] = [
            "name": name, "designer": designer, "source": source,
            "variants": models.map { m -> [String: Any] in
                ["id": m.key, "label": m.label, "model": m.model, "overall_length": m.length,
                 "calibers": m.calibers.map { ["value": $0.value, "label": $0.label] }]
            },
        ]
        do {
            let result = try await model.engine("preset_save", ["preset": preset, "replaces": existing?.id ?? ""],
                                                as: SaveResult.self)
            problems = result.problems
            if result.saved {
                onSaved()
                dismiss()
            }
        } catch { self.error = error.localizedDescription }
    }
}
