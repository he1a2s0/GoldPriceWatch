using System;
using System.Collections.Generic;
using System.Linq;
using GoldPriceWatch.Model;

namespace GoldPriceWatch.Core
{
    /// <summary>实际盈亏计算结果。</summary>
    public class ProfitResult
    {
        public decimal TotalBuyWeight { get; set; }
        public decimal TotalSellWeight { get; set; }
        public decimal RemainingWeight { get; set; }
        public decimal TotalCost { get; set; }
        public decimal RemainingCost { get; set; }
        public decimal GrossProceeds { get; set; }
        public decimal TotalFees { get; set; }
        public decimal NetProfit { get; set; }
    }

    /// <summary>
    /// 持仓成本与盈亏计算：移动加权平均法，与支付宝积存金的成本均价口径一致。
    /// 买入时累加成本并重算均价，卖出按当前均价结转成本且不改变均价。
    /// </summary>
    public static class TradingCalculator
    {
        /// <summary>
        /// 用移动加权平均法计算已实现盈亏与剩余持仓。
        /// 优先读取 OrderRecord.Amount（持久化字段），Amount 为 null 时回退 Price * Weight。
        /// </summary>
        public static ProfitResult CalculateRealizedProfit(IEnumerable<OrderRecord> orders, decimal feeRate)
        {
            var result = new ProfitResult();
            decimal remainingWeight = 0m;
            decimal remainingCost = 0m;
            decimal avgCost = 0m;
            decimal costOfSoldGoods = 0m;

            // 按成交时间顺序处理买入与卖出
            foreach (var order in orders.OrderBy(o => o.Time))
            {
                var weight = order.Weight;
                if (weight <= 0) continue;
                var amount = order.GetAmount;

                if (order.Side == OrderSide.Buy)
                {
                    result.TotalBuyWeight += weight;
                    result.TotalCost += amount;
                    remainingWeight += weight;
                    remainingCost += amount;
                    avgCost = remainingCost / remainingWeight;
                }
                else
                {
                    result.TotalSellWeight += weight;
                    result.GrossProceeds += amount;

                    // 按当前均价结转成本；卖出量超过持仓（录入误差）时只结转已有部分
                    var soldWeight = Math.Min(weight, remainingWeight);
                    costOfSoldGoods += soldWeight * avgCost;
                    remainingWeight -= soldWeight;
                    remainingCost = remainingWeight * avgCost;
                }
            }

            result.RemainingWeight = remainingWeight;
            result.RemainingCost = remainingCost;
            result.TotalFees = result.GrossProceeds * feeRate;
            result.NetProfit = result.GrossProceeds - result.TotalFees - costOfSoldGoods;

            return result;
        }

        /// <summary>保本卖出价 = 剩余成本 / (剩余重量 * (1 - 费率))。</summary>
        public static decimal CalculateBreakEvenPrice(decimal remainingCost, decimal remainingWeight, decimal feeRate)
        {
            if (remainingWeight == 0) return 0;
            return remainingCost / (remainingWeight * (1 - feeRate));
        }
    }
}
