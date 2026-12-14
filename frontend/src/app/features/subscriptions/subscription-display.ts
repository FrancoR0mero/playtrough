import { PlanCode, SubscriptionPlan, SubscriptionStatus } from './subscriptions-api';

const amount = new Intl.NumberFormat('es-AR', { maximumFractionDigits: 2 });

export const formatPlanAmount = (price: number) => amount.format(price);

export function monthlyPlanPrice(plan: SubscriptionPlan): string | null {
  return plan.price !== null && plan.interval === 'month'
    ? `${formatPlanAmount(plan.price)} ${plan.currency} por mes`
    : null;
}

export const PLAN_NAMES: Record<PlanCode, string> = { free: 'Free', premium: 'Premium' };

export const SUBSCRIPTION_STATUS: Record<SubscriptionStatus, string> = {
  none: 'Sin suscripción',
  pending: 'Pendiente de confirmación',
  active: 'Activa',
  pastDue: 'Pago pendiente',
  canceled: 'Renovación cancelada',
  expired: 'Vencida',
};
