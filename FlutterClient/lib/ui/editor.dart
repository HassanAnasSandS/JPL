import 'dart:convert';

import 'package:material_ui/material_ui.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import 'app.dart';
import 'catalog.dart';
import 'row_editor.dart';

class RecordEditor extends StatefulWidget {
  const RecordEditor({
    super.key,
    required this.state,
    required this.module,
    this.record,
  });
  final AppState state;
  final Module module;
  final Json? record;
  @override
  State<RecordEditor> createState() => _RecordEditorState();
}

class _RecordEditorState extends State<RecordEditor> {
  final form = GlobalKey<FormState>();
  final controllers = <String, TextEditingController>{};
  final values = <String, dynamic>{};
  final lookups = <String, List<Json>>{};
  bool loading = true, busy = false;
  String? error;
  @override
  void initState() {
    super.initState();
    load();
  }

  @override
  void dispose() {
    for (final c in controllers.values) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> load() async {
    try {
      Json data = widget.record ?? {};
      if (widget.record != null) {
        data = await widget.state.detail(
          widget.module.endpoint,
          widget.module.type,
          textOf(widget.record!, 'id'),
        );
      }
      if (widget.module.type == 'Format' && data.containsKey('kind')) {
        data = {...data, 'format': data['kind']};
      }
      values.addAll(data);
      for (final child in widget.module.fields.expand((f) => f.children)) {
        if (child.lookup != null && !lookups.containsKey(child.lookup)) {
          final type = child.lookup!;
          lookups[type] = await widget.state.lookup(
            modules.firstWhere((m) => m.type == type).endpoint,
            type,
          );
        }
      }
      for (final field in widget.module.fields) {
        values[field.key] ??= field.initial;
        if (field.kind == 'date') {
          values[field.key] ??= DateTime.now().toIso8601String();
        }
        if ([
          'text',
          'multiline',
          'password',
          'int',
          'decimal',
          'date',
        ].contains(field.kind)) {
          controllers[field.key] = TextEditingController(
            text: values[field.key]?.toString() ?? '',
          );
        }
        if (field.lookup != null && !lookups.containsKey(field.lookup)) {
          final type = field.lookup!;
          final endpoint = type == 'League'
              ? 'api/leagues'
              : modules.firstWhere((m) => m.type == type).endpoint;
          lookups[type] = await widget.state.lookup(endpoint, type);
        }
      }
      if (widget.module.type == 'Team' &&
          widget.state.local &&
          values['playerIds'] == null) {
        final links = await widget.state.store.all(
          widget.state.scope,
          'TeamPlayer',
        );
        final teamLinks = links
            .where((p) => p['teamId'] == values['id'])
            .toList();
        values['playerIds'] = teamLinks.map((p) => p['playerId']).toList();
        values['playingPlayerIds'] = teamLinks
            .where((p) => p['isPlaying'] == true)
            .map((p) => p['playerId'])
            .toList();
      }
      if (widget.module.type == 'NetSession' &&
          values['playerRosterJson'] != null) {
        values['playerIds'] = objects(
          object(jsonDecode(values['playerRosterJson']))['players'],
        ).map((p) => p['id']).toList();
      }
    } catch (e) {
      error = e.toString();
    }
    if (mounted) setState(() => loading = false);
  }

  Future<void> save() async {
    if (!form.currentState!.validate()) return;
    for (final f in widget.module.fields) {
      if (controllers.containsKey(f.key)) {
        final value = controllers[f.key]!.text.trim();
        values[f.key] = f.kind == 'int'
            ? int.tryParse(value)
            : f.kind == 'decimal'
            ? double.tryParse(value)
            : value.isEmpty
            ? null
            : value;
      }
    }
    for (final f in widget.module.fields.where((f) => f.kind == 'rows')) {
      final rows = objects(values[f.key]);
      final key = f.children.first.key;
      if (rows.map((r) => r[key]).toSet().length != rows.length) {
        setState(
          () => error =
              'Duplicate entries in ${f.label.toLowerCase()} are not allowed.',
        );
        return;
      }
    }
    if (widget.module.type == 'Tournament') {
      final groups = number(values, 'groupCount', 1),
          knockout = number(values, 'knockoutFormat', 2);
      final need = const {0: 8, 1: 4, 2: 4, 3: 2, 4: 0}[knockout]!;
      if (need > 0 && need % groups != 0) {
        setState(
          () => error = 'The knockout bracket does not fit this group count.',
        );
        return;
      }
      values['qualifyPerGroup'] = need ~/ groups;
      final teams = objects(values['teams']);
      if (teams.length < 2 ||
          teams.any((t) => number(t, 'groupNumber') > groups)) {
        setState(() => error = 'Select at least two teams and valid groups.');
        return;
      }
      for (var group = 1; group <= groups; group++) {
        if (teams.where((t) => number(t, 'groupNumber') == group).length <
            (need == 0 ? 2 : values['qualifyPerGroup'] as int)) {
          setState(() => error = 'Group $group does not have enough teams.');
          return;
        }
      }
    }
    if (values['teamAId'] != null && values['teamAId'] == values['teamBId']) {
      setState(() => error = 'Choose two different teams.');
      return;
    }
    if (widget.module.type == 'Team') {
      final squad = (values['playerIds'] as List? ?? []).toSet();
      final playing = (values['playingPlayerIds'] as List? ?? []).toSet();
      if (!squad.containsAll(playing) ||
          (values['captainPlayerId'] != null &&
              !squad.contains(values['captainPlayerId']))) {
        setState(
          () => error = 'The captain and playing XI must belong to the squad.',
        );
        return;
      }
    }
    if (widget.module.type == 'Match') {
      final toss = values['tossWinnerTeamId'];
      if (toss != null &&
          toss != values['teamAId'] &&
          toss != values['teamBId']) {
        setState(() => error = 'The toss winner must be Team A or Team B.');
        return;
      }
      values['status'] ??= 0;
      values['isLiveTelecast'] = false;
    }
    if (widget.module.type == 'User' &&
        widget.record == null &&
        values['password'] == null) {
      setState(() => error = 'A password is required for a new user.');
      return;
    }
    if (widget.module.type == 'NetSession') {
      final ids = values.remove('playerIds') as List? ?? [];
      if (ids.length < 2) {
        setState(() => error = 'Select at least two participants.');
        values['playerIds'] = ids;
        return;
      }
      values['playerRosterJson'] = jsonEncode({
        'players': lookups['Player']!
            .where((p) => ids.contains(p['id']))
            .map((p) => {'id': p['id'], 'fullName': p['fullName']})
            .toList(),
      });
      values['status'] ??= 0;
    }
    setState(() {
      busy = true;
      error = null;
    });
    try {
      await widget.state.save(
        widget.module.endpoint,
        widget.module.type,
        values,
        create: widget.record == null,
      );
      if (mounted) Navigator.pop(context, true);
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: Text(
        '${widget.record == null ? 'Add' : 'Edit'} ${widget.module.type}',
      ),
    ),
    body: loading
        ? const Center(child: CircularProgressIndicator())
        : error != null && controllers.isEmpty
        ? ErrorPanel(message: error!, retry: load)
        : Align(
            alignment: Alignment.topCenter,
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 720),
              child: Form(
                key: form,
                child: ListView(
                  padding: const EdgeInsets.all(24),
                  children: [
                    ...widget.module.fields.map(
                      (f) => Padding(
                        padding: const EdgeInsets.only(bottom: 16),
                        child: field(f),
                      ),
                    ),
                    if (error != null)
                      Padding(
                        padding: const EdgeInsets.only(bottom: 16),
                        child: Text(
                          error!,
                          style: const TextStyle(color: Colors.red),
                        ),
                      ),
                    FilledButton(
                      onPressed: busy ? null : save,
                      child: Text(busy ? 'Saving…' : 'Save'),
                    ),
                  ],
                ),
              ),
            ),
          ),
  );
  Widget field(FieldSpec f) {
    if (f.kind == 'rows') {
      final rows = objects(values[f.key]);
      Future<void> editRow([int? index]) async {
        final result = await showDialog<Json>(
          context: context,
          builder: (context) => RowEditor(
            title: f.label,
            fields: f.children,
            lookups: lookups,
            initial: index == null ? null : rows[index],
          ),
        );
        if (result != null && mounted) {
          setState(() {
            if (index == null) {
              rows.add(result);
            } else {
              rows[index] = result;
            }
            values[f.key] = rows;
          });
        }
      }

      String label(Json row) {
        final key = f.children.first.key;
        final type = f.children.first.lookup;
        final matches = (lookups[type] ?? <Json>[]).where(
          (r) => r['id'] == row[key],
        );
        return matches.isEmpty ? f.label : titleFor(matches.first);
      }

      return Card(
        child: Padding(
          padding: const EdgeInsets.all(12),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(f.label, style: Theme.of(context).textTheme.titleMedium),
              ...List.generate(
                rows.length,
                (i) => ListTile(
                  contentPadding: EdgeInsets.zero,
                  title: Text(label(rows[i])),
                  subtitle: Text(
                    rows[i]['amount'] != null
                        ? '${rows[i]['amount']} · ${rows[i]['status']}'
                        : 'Group ${rows[i]['groupNumber']}',
                  ),
                  onTap: busy ? null : () => editRow(i),
                  trailing: IconButton(
                    tooltip: 'Remove',
                    onPressed: busy
                        ? null
                        : () => setState(() {
                            rows.removeAt(i);
                            values[f.key] = rows;
                          }),
                    icon: const Icon(Icons.remove_circle_outline),
                  ),
                ),
              ),
              TextButton.icon(
                onPressed: busy ? null : editRow,
                icon: const Icon(Icons.add),
                label: const Text('Add entry'),
              ),
            ],
          ),
        ),
      );
    }
    if (f.kind == 'bool') {
      return SwitchListTile.adaptive(
        contentPadding: EdgeInsets.zero,
        title: Text(f.label),
        value: values[f.key] == true,
        onChanged: busy ? null : (v) => setState(() => values[f.key] = v),
      );
    }
    if (f.kind == 'multi') {
      final rows = lookups[f.lookup] ?? [],
          selected = List<String>.from(values[f.key] as List? ?? []);
      return Card(
        child: ExpansionTile(
          title: Text('${f.label} (${selected.length})'),
          children: rows
              .map(
                (row) => CheckboxListTile(
                  title: Text(titleFor(row)),
                  value: selected.contains(row['id']),
                  onChanged: busy
                      ? null
                      : (value) => setState(() {
                          value == true
                              ? selected.add(textOf(row, 'id'))
                              : selected.remove(row['id']);
                          values[f.key] = selected;
                        }),
                ),
              )
              .toList(),
        ),
      );
    }
    if (['lookup', 'enum', 'enumInt'].contains(f.kind)) {
      final options = f.kind == 'lookup'
          ? {
              for (final row in lookups[f.lookup] ?? <Json>[])
                textOf(row, 'id'): titleFor(row),
            }
          : f.options;
      final value = values[f.key]?.toString();
      return DropdownButtonFormField<String>(
        key: ValueKey('${f.key}:$value:${options.length}'),
        initialValue: options.containsKey(value) ? value : null,
        isExpanded: true,
        decoration: InputDecoration(labelText: f.label),
        items: [
          if (!f.required)
            const DropdownMenuItem(value: '', child: Text('None')),
          ...options.entries.map(
            (e) => DropdownMenuItem(
              value: e.key,
              child: Text(e.value, overflow: TextOverflow.ellipsis),
            ),
          ),
        ],
        validator: (v) => f.required && (v == null || v.isEmpty)
            ? 'Choose ${f.label.toLowerCase()}.'
            : null,
        onChanged: busy
            ? null
            : (v) => setState(() {
                values[f.key] = f.kind == 'enumInt'
                    ? int.tryParse(v ?? '')
                    : v == ''
                    ? null
                    : v;
                if (f.key == 'formatId' && v != null && v.isNotEmpty) {
                  final preset = lookups['Format']!.firstWhere(
                    (r) => r['id'] == v,
                  );
                  values['format'] = preset['kind'] ?? preset['format'];
                  values['oversMode'] = preset['oversMode'];
                  values['oversLimit'] = preset['oversLimit'];
                  controllers['oversLimit']?.text = '${preset['oversLimit']}';
                }
              }),
      );
    }
    return TextFormField(
      controller: controllers[f.key],
      enabled: !busy,
      obscureText: f.kind == 'password',
      maxLines: f.kind == 'multiline' ? 4 : 1,
      keyboardType: ['int', 'decimal'].contains(f.kind)
          ? const TextInputType.numberWithOptions(decimal: true)
          : TextInputType.text,
      readOnly: f.kind == 'date',
      decoration: InputDecoration(
        labelText: f.label,
        suffixIcon: f.kind == 'date'
            ? const Icon(Icons.calendar_today_outlined)
            : null,
      ),
      onTap: f.kind == 'date'
          ? () async {
              final initial =
                  DateTime.tryParse(controllers[f.key]!.text) ?? DateTime.now();
              final date = await showDatePicker(
                context: context,
                initialDate: initial,
                firstDate: DateTime(2000),
                lastDate: DateTime(2100),
              );
              if (date != null && mounted) {
                final time = await showTimePicker(
                  context: context,
                  initialTime: TimeOfDay.fromDateTime(initial),
                );
                controllers[f.key]!.text = DateTime(
                  date.year,
                  date.month,
                  date.day,
                  time?.hour ?? initial.hour,
                  time?.minute ?? initial.minute,
                ).toIso8601String();
              }
            }
          : null,
      validator: (v) {
        if (f.required && (v == null || v.trim().isEmpty)) {
          return '${f.label} is required.';
        }
        if (['int', 'decimal'].contains(f.kind) && v != null && v.isNotEmpty) {
          final n = f.kind == 'int' ? int.tryParse(v) : double.tryParse(v);
          if (n == null || n < 0) return 'Enter a valid non-negative number.';
          if (f.key == 'oversLimit' && (n < 1 || n > 100)) {
            return 'Overs must be between 1 and 100.';
          }
        }
        return null;
      },
    );
  }
}
