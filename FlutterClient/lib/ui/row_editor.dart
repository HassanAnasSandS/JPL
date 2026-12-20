import 'package:material_ui/material_ui.dart';

import '../core/models.dart';
import 'catalog.dart';

class RowEditor extends StatefulWidget {
  const RowEditor({
    super.key,
    required this.title,
    required this.fields,
    required this.lookups,
    this.initial,
  });
  final String title;
  final List<FieldSpec> fields;
  final Map<String, List<Json>> lookups;
  final Json? initial;
  @override
  State<RowEditor> createState() => _RowEditorState();
}

class _RowEditorState extends State<RowEditor> {
  final form = GlobalKey<FormState>();
  late Json values;
  final controllers = <String, TextEditingController>{};
  @override
  void initState() {
    super.initState();
    values = {...?widget.initial};
    for (final f in widget.fields) {
      values[f.key] ??= f.initial;
      if (!['lookup', 'enum', 'enumInt', 'bool'].contains(f.kind)) {
        controllers[f.key] = TextEditingController(
          text: values[f.key]?.toString() ?? '',
        );
      }
    }
  }

  @override
  void dispose() {
    for (final c in controllers.values) {
      c.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: Text(widget.title),
    content: SizedBox(
      width: 420,
      child: Form(
        key: form,
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: widget.fields
                .map(
                  (f) => Padding(
                    padding: const EdgeInsets.only(bottom: 16),
                    child: field(f),
                  ),
                )
                .toList(),
          ),
        ),
      ),
    ),
    actions: [
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: const Text('Cancel'),
      ),
      FilledButton(
        onPressed: () {
          if (!form.currentState!.validate()) return;
          for (final f in widget.fields) {
            final c = controllers[f.key];
            if (c != null) {
              values[f.key] = f.kind == 'int'
                  ? int.parse(c.text)
                  : f.kind == 'decimal'
                  ? double.parse(c.text)
                  : c.text.trim();
            }
          }
          Navigator.pop(context, values);
        },
        child: const Text('Save'),
      ),
    ],
  );
  Widget field(FieldSpec f) {
    if (f.kind == 'bool') {
      return SwitchListTile(
        title: Text(f.label),
        value: values[f.key] == true,
        onChanged: (v) => setState(() => values[f.key] = v),
      );
    }
    if (['lookup', 'enum', 'enumInt'].contains(f.kind)) {
      final options = f.kind == 'lookup'
          ? {
              for (final r in widget.lookups[f.lookup] ?? <Json>[])
                textOf(r, 'id'): titleFor(r),
            }
          : f.options;
      return DropdownButtonFormField<String>(
        initialValue: options.containsKey(values[f.key]?.toString())
            ? values[f.key]?.toString()
            : null,
        isExpanded: true,
        decoration: InputDecoration(labelText: f.label),
        items: options.entries
            .map(
              (e) => DropdownMenuItem(
                value: e.key,
                child: Text(e.value, overflow: TextOverflow.ellipsis),
              ),
            )
            .toList(),
        onChanged: (v) =>
            values[f.key] = f.kind == 'enumInt' ? int.parse(v!) : v,
        validator: (v) =>
            f.required && v == null ? 'Choose ${f.label.toLowerCase()}.' : null,
      );
    }
    return TextFormField(
      controller: controllers[f.key],
      decoration: InputDecoration(labelText: f.label),
      keyboardType: const TextInputType.numberWithOptions(decimal: true),
      validator: (v) {
        if (f.required && (v == null || v.trim().isEmpty)) return 'Required.';
        if (['int', 'decimal'].contains(f.kind)) {
          final n = f.kind == 'int'
              ? int.tryParse(v ?? '')
              : double.tryParse(v ?? '');
          if (n == null || !n.isFinite || n < 0) {
            return 'Enter a valid non-negative amount.';
          }
        }
        return null;
      },
    );
  }
}
