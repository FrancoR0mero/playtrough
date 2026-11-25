export const CONTENT_TYPES = {
  review: 'Reseña',
  comment: 'Comentario',
  message: 'Mensaje',
  profile: 'Perfil',
};
export const CASE_STATES = {
  open: 'Abierto',
  inReview: 'En revisión',
  resolved: 'Resuelto',
  dismissed: 'Descartado',
};
export const PRIORITIES = { normal: 'Normal', high: 'Alta' };
export const ACTIONS = {
  hide: 'Ocultar',
  warn: 'Advertir',
  dismiss: 'Descartar',
  restore: 'Restaurar',
  confirmHide: 'Mantener oculto',
};
export const ANALYSIS_STATES = {
  pending: 'Pendiente',
  processing: 'En análisis',
  retryScheduled: 'Reintento programado',
  failed: 'Fallido',
  completed: 'Completado',
  superseded: 'Versión sustituida',
};
export const RECOMMENDATIONS = { allow: 'Permitir', review: 'Revisar', hide: 'Ocultar' };
export const SOURCES = { human: 'Humano', ai: 'IA' };
export const VISIBILITY = {
  visible: 'Visible',
  hiddenByModeration: 'Oculto por moderación',
  unavailable: 'No disponible',
};
export const REPORT_REASONS = {
  harassment: 'Acoso o insultos',
  hate: 'Discriminación u odio',
  spam: 'Spam',
  other: 'Otro',
};

export function label(values: Record<string, string>, key: string) {
  return values[key] ?? key;
}
export const APPEAL_STATES = {
  pending: 'Solicitud en revisión',
  accepted: 'Solicitud aceptada',
  rejected: 'Solicitud rechazada',
};
