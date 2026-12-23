import 'package:flutter/foundation.dart';

import 'scan_draft.dart';

/// Only the ordered references and adjustments change between edits.
/// A camera batch becomes one entry once the user accepts it.
class ScanHistory {
  static const maxSteps = 16;
  final List<ScanDraft> _states = [];
  int _at = -1;
  bool get canUndo => _at > 0;
  bool get canRedo => _at + 1 < _states.length;
  // The editor cannot restore a document with no pages. Only explicit
  // deletion may empty it, with a restore action on the empty screen.
  bool canStepWithPages({required bool redo}) {
    if (redo ? !canRedo : !canUndo) return false;
    return _states[_at + (redo ? 1 : -1)].pages.isNotEmpty;
  }

  Set<ScanPhoto> get retained => {
    for (final state in _states)
      for (final page in state.pages) page.photo,
  };

  static bool samePage(DraftPage a, DraftPage b) =>
      identical(a.photo, b.photo) &&
      listEquals(a.corners, b.corners) &&
      a.filter == b.filter &&
      a.turns == b.turns &&
      a.brightness == b.brightness &&
      a.contrast == b.contrast;

  bool _matches(ScanDraft a, ScanDraft b) {
    if (a.name != b.name ||
        a.filter != b.filter ||
        a.size != b.size ||
        a.pages.length != b.pages.length) {
      return false;
    }
    for (var i = 0; i < a.pages.length; i++) {
      if (!samePage(a.pages[i], b.pages[i])) return false;
    }
    return true;
  }

  void start(ScanDraft initial) {
    _states
      ..clear()
      ..add(initial);
    _at = 0;
  }

  void record(ScanDraft state) {
    if (_at >= 0 && _matches(_states[_at], state)) return;
    _states.removeRange(_at + 1, _states.length);
    _states.add(state);
    if (_states.length > maxSteps + 1) _states.removeAt(0);
    _at = _states.length - 1;
  }

  ScanDraft? step({required bool redo}) {
    if (redo ? !canRedo : !canUndo) return null;
    _at += redo ? 1 : -1;
    return _states[_at];
  }
}
