import SwiftUI

struct ResolveSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var numbers: [String: String] = [:]
    @State private var resolved: Set<String> = []
    @State private var confirmSerial: String?
    @State private var working = false
    @State private var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            Text("Resolve pending items").font(.title2.bold())
            Text("Pending means Sign & Submit was clicked but the confirmation was never seen. Check the eForms dashboard for this serial before choosing.")
            Text("Already approved? Close this, open the item and choose Mark Approved.").font(.callout).foregroundStyle(.secondary)
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    ForEach(model.snapshot.items.filter { $0.status == "pending" && !resolved.contains($0.serial) }) { item in
                        VStack(alignment: .leading, spacing: 10) {
                            Text(item.serial).font(.system(.headline, design: .monospaced))
                            HStack {
                                TextField("Application number (digits only)", text: Binding(get: { numbers[item.serial] ?? "" }, set: {
                                    numbers[item.serial] = $0.filter { $0 >= "0" && $0 <= "9" }
                                })).textFieldStyle(DeskTextFieldStyle())
                                Button("It was filed") { resolve(item.serial, filed: true) }
                                    .disabled((numbers[item.serial] ?? "").isEmpty)
                            }
                            Button("It was NOT filed: put it back in the queue") { confirmSerial = item.serial }
                        }.padding(14).background(.quaternary.opacity(0.3), in: RoundedRectangle(cornerRadius: 10))
                    }
                }.disabled(working)
            }
            if let error { Text(error).foregroundStyle(.red) }
            HStack { Spacer(); Button("Close") { dismiss() }.disabled(working) }
        }
        .padding(24).frame(width: 680, height: 480)
        .interactiveDismissDisabled(working)
        .alert("Return \(confirmSerial ?? "") to the queue?", isPresented: Binding(get: { confirmSerial != nil }, set: { if !$0 { confirmSerial = nil } })) {
            Button("Cancel", role: .cancel) { confirmSerial = nil }
            Button("It was NOT filed", role: .destructive) {
                if let serial = confirmSerial { resolve(serial, filed: false) }
                confirmSerial = nil
            }
        } message: { Text("Confirm that you checked the eForms dashboard and this serial was not filed.") }
    }

    private func resolve(_ serial: String, filed: Bool) {
        working = true
        error = nil
        Task {
            do {
                _ = try await model.engine("resolve", ["serial": serial, "filed": filed, "number": numbers[serial] ?? ""], as: Ignored.self)
                resolved.insert(serial)
                model.didWrite("\(serial): \(filed ? "filed" : "returned to queue")")
            } catch { self.error = error.localizedDescription }
            working = false
        }
    }
}
