import 'dart:async';

import 'package:material_ui/material_ui.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import 'catalog.dart';
import 'module_page.dart';
import 'sync_page.dart';
import 'subscription_notice.dart';

const navy = Color(0xff0d1b2a),
    gold = Color(0xffd4af37),
    lime = Color(0xffb6ff3b);
ThemeData cricTheme() => ThemeData(
  useMaterial3: true,
  fontFamily: 'OpenSans',
  colorScheme: ColorScheme.fromSeed(
    seedColor: gold,
    primary: navy,
    secondary: gold,
    surface: Colors.white,
  ),
  scaffoldBackgroundColor: const Color(0xfff2f4f7),
  appBarTheme: const AppBarTheme(
    backgroundColor: navy,
    foregroundColor: Colors.white,
  ),
  inputDecorationTheme: InputDecorationTheme(
    filled: true,
    fillColor: Colors.white,
    border: OutlineInputBorder(
      borderRadius: BorderRadius.circular(12),
      borderSide: const BorderSide(color: Color(0xffd0d7e0)),
    ),
  ),
  filledButtonTheme: FilledButtonThemeData(
    style: FilledButton.styleFrom(
      backgroundColor: gold,
      foregroundColor: navy,
      minimumSize: const Size(48, 48),
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
    ),
  ),
  cardTheme: const CardThemeData(
    elevation: 0,
    margin: EdgeInsets.symmetric(vertical: 5),
  ),
);

class Cric360App extends StatelessWidget {
  const Cric360App({super.key, required this.state});
  final AppState state;
  @override
  Widget build(BuildContext context) => ListenableBuilder(
    listenable: state,
    builder: (context, _) => MaterialApp(
      key: ValueKey(state.session?.userId),
      title: 'Cric360',
      debugShowCheckedModeBanner: false,
      theme: cricTheme(),
      home: ListenableBuilder(
        listenable: state,
        builder: (context, _) => state.session == null
            ? LoginPage(state: state)
            : HomePage(key: ValueKey(state.session!.userId), state: state),
      ),
    ),
  );
}

class Brand extends StatefulWidget {
  const Brand({super.key, this.compact = false});
  final bool compact;
  @override
  State<Brand> createState() => _BrandState();
}

class _BrandState extends State<Brand> {
  static const slogans = [
    '🏏 Players, Teams, Nets, Matches, Tournaments & Series',
    '🔴 Ball-by-Ball Live Score & Streaming 🤖 AI Commentary',
    '📊 Advance Analytics & Leaderboards',
    '📈 Complete Statistics & Rankings',
  ];
  int index = 0;
  Timer? timer;
  @override
  void initState() {
    super.initState();
    timer = Timer.periodic(const Duration(milliseconds: 3800), (_) {
      if (mounted) setState(() => index = (index + 1) % slogans.length);
    });
  }

  @override
  void dispose() {
    timer?.cancel();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => Column(
    mainAxisSize: MainAxisSize.min,
    children: [
      Image.asset(
        'assets/images/cric360_logo.png',
        height: widget.compact ? 72 : 140,
        semanticLabel: 'Cric360 logo',
      ),
      const SizedBox(height: 10),
      Text(
        'CRIC360',
        style: TextStyle(
          color: lime,
          fontSize: widget.compact ? 14 : 22,
          fontWeight: FontWeight.bold,
          letterSpacing: 2,
        ),
      ),
      const SizedBox(height: 8),
      SizedBox(
        height: 42,
        child: AnimatedSwitcher(
          duration: const Duration(milliseconds: 250),
          child: Text(
            slogans[index],
            key: ValueKey(index),
            textAlign: TextAlign.center,
            style: const TextStyle(color: Color(0xffb8c4d4), fontSize: 12),
          ),
        ),
      ),
    ],
  );
}

class LoginPage extends StatefulWidget {
  const LoginPage({super.key, required this.state});
  final AppState state;
  @override
  State<LoginPage> createState() => _LoginPageState();
}

class _LoginPageState extends State<LoginPage> {
  final username = TextEditingController(), password = TextEditingController();
  bool busy = false, hidden = true;
  String? error;
  @override
  void dispose() {
    username.dispose();
    password.dispose();
    super.dispose();
  }

  Future<void> login({bool guest = false}) async {
    if (busy) return;
    if (!guest && (username.text.trim().isEmpty || password.text.isEmpty)) {
      setState(() => error = 'Enter your username and password.');
      return;
    }
    setState(() {
      busy = true;
      error = null;
    });
    try {
      await widget.state.login(
        guest ? 'user' : username.text,
        guest ? 'user123' : password.text,
      );
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    backgroundColor: navy,
    body: SafeArea(
      child: LayoutBuilder(
        builder: (context, size) => SingleChildScrollView(
          child: ConstrainedBox(
            constraints: BoxConstraints(minHeight: size.maxHeight),
            child: Center(
              child: Container(
                width: 420,
                padding: const EdgeInsets.all(28),
                child: AutofillGroup(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      const Brand(),
                      const SizedBox(height: 24),
                      TextField(
                        controller: username,
                        enabled: !busy,
                        autofillHints: const [AutofillHints.username],
                        textInputAction: TextInputAction.next,
                        decoration: const InputDecoration(
                          labelText: 'Username',
                          prefixIcon: Icon(Icons.person_outline),
                        ),
                      ),
                      const SizedBox(height: 12),
                      TextField(
                        controller: password,
                        enabled: !busy,
                        obscureText: hidden,
                        autofillHints: const [AutofillHints.password],
                        onSubmitted: (_) => login(),
                        decoration: InputDecoration(
                          labelText: 'Password',
                          prefixIcon: const Icon(Icons.lock_outline),
                          suffixIcon: IconButton(
                            tooltip: hidden ? 'Show password' : 'Hide password',
                            onPressed: () => setState(() => hidden = !hidden),
                            icon: Icon(
                              hidden
                                  ? Icons.visibility_outlined
                                  : Icons.visibility_off_outlined,
                            ),
                          ),
                        ),
                      ),
                      const SizedBox(height: 18),
                      SizedBox(
                        width: double.infinity,
                        child: FilledButton(
                          onPressed: busy ? null : login,
                          child: Text(busy ? 'Signing in…' : 'Login'),
                        ),
                      ),
                      const SizedBox(height: 12),
                      SizedBox(
                        width: double.infinity,
                        child: OutlinedButton(
                          style: OutlinedButton.styleFrom(
                            foregroundColor: lime,
                            side: const BorderSide(color: lime),
                            minimumSize: const Size(48, 52),
                          ),
                          onPressed: busy ? null : () => login(guest: true),
                          child: const Text('Continue Without Login'),
                        ),
                      ),
                      if (busy)
                        const Padding(
                          padding: EdgeInsets.all(16),
                          child: CircularProgressIndicator(color: lime),
                        ),
                      if (error != null || widget.state.notice != null)
                        Padding(
                          padding: const EdgeInsets.only(top: 16),
                          child: Text(
                            error ?? widget.state.notice!,
                            textAlign: TextAlign.center,
                            style: const TextStyle(color: Color(0xffff6b6b)),
                          ),
                        ),
                    ],
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    ),
  );
}

class HomePage extends StatefulWidget {
  const HomePage({super.key, required this.state});
  final AppState state;
  @override
  State<HomePage> createState() => _HomePageState();
}

class _HomePageState extends State<HomePage> {
  Module? selected;
  final Set<String> opened = {};
  String? cachedScope;
  Timer? calendarTimer;
  int calendarDay = DateTime.now().day;
  bool workspace = false;
  AppState get state => widget.state;
  @override
  void initState() {
    super.initState();
    calendarTimer = Timer.periodic(const Duration(minutes: 1), (_) {
      if (DateTime.now().day != calendarDay) {
        calendarDay = DateTime.now().day;
        state.markDataChanged();
      }
    });
  }

  @override
  void dispose() {
    calendarTimer?.cancel();
    super.dispose();
  }

  List<Module> get visible => state.session!.isPlatform
      ? platformModules
      : modules
            .where(
              (m) =>
                  !m.catalog || state.session!.canViewCatalog(state.leagueId),
            )
            .toList();
  @override
  Widget build(BuildContext context) {
    if (!workspace) return _chooser(context);
    final items = visible,
        current = selected != null && visible.contains(selected)
            ? selected!
            : visible.first;
    final wide = MediaQuery.sizeOf(context).width >= 1000;
    if (cachedScope != state.scope) {
      opened.clear();
      cachedScope = state.scope;
    }
    opened.add(current.type);
    final cached = items.where((m) => opened.contains(m.type)).toList();
    final sidebar = _sidebar(context, items, current);
    return Scaffold(
      appBar: AppBar(
        title: Text(current.title),
        actions: [
          if (state.local && state.session!.isHome(state.leagueId))
            IconButton(
              tooltip: 'Sync logs',
              onPressed: () async {
                await Navigator.of(context).push(
                  MaterialPageRoute(builder: (_) => SyncPage(state: state)),
                );
                if (mounted) setState(() {});
              },
              icon: const Icon(Icons.sync),
            ),
          IconButton(
            tooltip: 'Home',
            onPressed: () => setState(() => workspace = false),
            icon: const Icon(Icons.home_outlined),
          ),
        ],
      ),
      drawer: wide ? null : Drawer(width: 280, child: sidebar),
      body: Row(
        children: [
          if (wide) SizedBox(width: 280, child: sidebar),
          Expanded(
            child: Column(
              children: [
                SubscriptionNotice(state: state),
                Expanded(
                  child: IndexedStack(
                    index: cached.indexOf(current),
                    children: cached
                        .map(
                          (m) => ModulePage(
                            key: ValueKey('${state.scope}:${m.type}'),
                            state: state,
                            module: m,
                            active: m == current,
                          ),
                        )
                        .toList(),
                  ),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _chooser(BuildContext context) => Scaffold(
    backgroundColor: navy,
    body: SafeArea(
      child: Center(
        child: SingleChildScrollView(
          padding: const EdgeInsets.all(24),
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 480),
            child: Column(
              children: [
                const Brand(),
                const SizedBox(height: 18),
                const Text(
                  'Where do you want to go?',
                  style: TextStyle(color: Colors.white, fontSize: 18),
                ),
                const SizedBox(height: 12),
                Text(
                  '${state.session!.username} · ${state.session!.roleLabel}',
                  style: const TextStyle(color: lime),
                ),
                const SizedBox(height: 24),
                SubscriptionNotice(state: state),
                if (state.session!.isPlatform)
                  _choice(
                    'Users & Leagues',
                    'Manage platform accounts and leagues',
                    Icons.manage_accounts_outlined,
                    () => setState(() => workspace = true),
                  )
                else ...[
                  if (state.leagueId != null)
                    _choice(
                      state.leagueName.isEmpty ? 'My League' : state.leagueName,
                      state.local
                          ? 'Offline workspace · Sync when ready'
                          : 'Matches, players, statistics and more',
                      Icons.sports_cricket,
                      () => setState(() => workspace = true),
                    ),
                  _choice(
                    'Leagues',
                    'Explore leagues and live cricket',
                    Icons.public,
                    () async {
                      await Navigator.of(context).push(
                        MaterialPageRoute(
                          builder: (_) => LeaguePicker(state: state),
                        ),
                      );
                      if (mounted && state.leagueId != null) {
                        setState(() => workspace = true);
                      }
                    },
                  ),
                ],
                const SizedBox(height: 20),
                TextButton(
                  onPressed: state.syncing ? null : state.logout,
                  child: const Text('Logout', style: TextStyle(color: lime)),
                ),
              ],
            ),
          ),
        ),
      ),
    ),
  );
  Widget _choice(
    String title,
    String subtitle,
    IconData icon,
    VoidCallback action,
  ) => Card(
    color: const Color(0xff152033),
    child: ListTile(
      contentPadding: const EdgeInsets.all(18),
      leading: Icon(icon, color: lime, size: 32),
      title: Text(
        title,
        style: const TextStyle(
          color: Colors.white,
          fontWeight: FontWeight.bold,
        ),
      ),
      subtitle: Text(
        subtitle,
        style: const TextStyle(color: Color(0xffb8c4d4)),
      ),
      trailing: const Icon(Icons.chevron_right, color: lime),
      onTap: action,
    ),
  );
  Widget _sidebar(BuildContext context, List<Module> items, Module current) =>
      ColoredBox(
        color: navy,
        child: SafeArea(
          child: Column(
            children: [
              Padding(
                padding: const EdgeInsets.fromLTRB(16, 18, 16, 8),
                child: Column(
                  children: [
                    const Brand(compact: true),
                    Text(
                      state.session!.isPlatform
                          ? 'Users & Leagues'
                          : state.leagueName,
                      textAlign: TextAlign.center,
                      style: const TextStyle(
                        color: lime,
                        fontWeight: FontWeight.bold,
                        fontSize: 16,
                      ),
                    ),
                  ],
                ),
              ),
              Expanded(
                child: ListView.builder(
                  itemCount: items.length,
                  itemBuilder: (context, index) {
                    final module = items[index];
                    return ListTile(
                      selected: current == module,
                      selectedTileColor: const Color(0x33d4af37),
                      leading: Icon(
                        module.icon,
                        color: current == module ? lime : Colors.white70,
                      ),
                      title: Text(
                        module.title,
                        style: TextStyle(
                          color: current == module ? lime : Colors.white,
                          fontSize: 14,
                        ),
                      ),
                      onTap: () {
                        setState(() => selected = module);
                        if (Scaffold.maybeOf(context)?.isDrawerOpen == true) {
                          Navigator.of(context).pop();
                        }
                      },
                    );
                  },
                ),
              ),
              Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  children: [
                    Text(
                      state.session!.username,
                      style: const TextStyle(color: Colors.white),
                    ),
                    Text(
                      state.session!.roleLabel,
                      style: const TextStyle(color: lime, fontSize: 12),
                    ),
                    const SizedBox(height: 12),
                    SizedBox(
                      width: double.infinity,
                      child: FilledButton(
                        style: FilledButton.styleFrom(
                          backgroundColor: const Color(0xffb00020),
                          foregroundColor: Colors.white,
                        ),
                        onPressed: state.syncing
                            ? null
                            : () async {
                                final yes = await showDialog<bool>(
                                  context: context,
                                  builder: (context) => AlertDialog(
                                    title: const Text('Logout'),
                                    content: const Text(
                                      'Sign out of Cric360? Saved offline changes will stay on this device.',
                                    ),
                                    actions: [
                                      TextButton(
                                        onPressed: () =>
                                            Navigator.pop(context, false),
                                        child: const Text('Cancel'),
                                      ),
                                      FilledButton(
                                        onPressed: () =>
                                            Navigator.pop(context, true),
                                        child: const Text('Logout'),
                                      ),
                                    ],
                                  ),
                                );
                                if (yes == true) await state.logout();
                              },
                        child: const Text('Logout'),
                      ),
                    ),
                  ],
                ),
              ),
            ],
          ),
        ),
      );
}

class LeaguePicker extends StatefulWidget {
  const LeaguePicker({super.key, required this.state});
  final AppState state;
  @override
  State<LeaguePicker> createState() => _LeaguePickerState();
}

class _LeaguePickerState extends State<LeaguePicker> {
  late Future<PageResult> rows;
  @override
  void initState() {
    super.initState();
    rows = load();
  }

  Future<PageResult> load() async {
    if (widget.state.local) {
      final home = widget.state.session!.homeLeague;
      return PageResult([
        if (home != null)
          {
            'id': home,
            'name': textOf(
              widget.state.session!.data,
              'leagueName',
              'My League',
            ),
          },
      ], home == null ? 0 : 1);
    }
    return PageResult.fromJson(await widget.state.api.request('api/leagues'));
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: const Text('Select a league')),
    body: FutureBuilder<PageResult>(
      future: rows,
      builder: (context, snapshot) {
        if (snapshot.hasError) {
          return ErrorPanel(
            message: snapshot.error.toString(),
            retry: () => setState(() => rows = load()),
          );
        }
        if (!snapshot.hasData) {
          return const Center(child: CircularProgressIndicator());
        }
        final items = snapshot.data!.items;
        return ListView.builder(
          padding: const EdgeInsets.all(20),
          itemCount: items.length,
          itemBuilder: (context, index) {
            final league = items[index];
            return Card(
              child: ListTile(
                leading: const CircleAvatar(child: Icon(Icons.sports_cricket)),
                title: Text(titleFor(league)),
                subtitle: Text(
                  '${number(league, 'liveMatchCount')} live matches · ${number(league, 'liveNetsCount')} live nets',
                ),
                trailing: const Icon(Icons.chevron_right),
                onTap: () async {
                  await widget.state.selectLeague(league);
                  if (context.mounted) Navigator.pop(context);
                },
              ),
            );
          },
        );
      },
    ),
  );
}

class ErrorPanel extends StatelessWidget {
  const ErrorPanel({super.key, required this.message, required this.retry});
  final String message;
  final VoidCallback retry;
  @override
  Widget build(BuildContext context) => Center(
    child: Padding(
      padding: const EdgeInsets.all(24),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          const Icon(Icons.cloud_off_outlined, size: 48),
          const SizedBox(height: 16),
          Text(message, textAlign: TextAlign.center),
          const SizedBox(height: 16),
          FilledButton(onPressed: retry, child: const Text('Try again')),
        ],
      ),
    ),
  );
}
