import 'package:flutter/material.dart';
import '../services/session.dart';
import 'scans/signed_contract_list_page.dart';
import 'scans/scanned_contracts_page.dart';
import 'support/tickets_page.dart';

/// The app after sign-in: Scan and Hỗ trợ, each the customer's or the employee's own.
class HomePage extends StatefulWidget {
  const HomePage({super.key});
  @override
  State<HomePage> createState() => _HomePageState();
}

class _HomePageState extends State<HomePage> {
  int _tab = 0;

  @override
  Widget build(BuildContext context) {
    final session = SessionService.current;
    if (session == null) {
      WidgetsBinding.instance.addPostFrameCallback(
        (_) => Navigator.of(context).pushNamedAndRemoveUntil('/', (_) => false),
      );
      return const Scaffold();
    }
    final pages = session.isCustomer
        ? const [SignedContractListPage(), TicketsPage()]
        : const [StaffScanHome(), TicketsPage()];
    return Scaffold(
      body: IndexedStack(index: _tab, children: pages),
      bottomNavigationBar: NavigationBar(
        selectedIndex: _tab,
        onDestinationSelected: (i) => setState(() => _tab = i),
        destinations: const [
          NavigationDestination(
            icon: Icon(Icons.document_scanner_outlined),
            selectedIcon: Icon(Icons.document_scanner),
            label: 'Scan',
          ),
          NavigationDestination(
            icon: Icon(Icons.support_agent_outlined),
            selectedIcon: Icon(Icons.support_agent),
            label: 'Hỗ trợ',
          ),
        ],
      ),
    );
  }
}
